using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Portal.E2E.Tests;

[Collection(E2ECollection.Name)]
public sealed class NotificationE2ETests(PlaywrightFixture fixture)
{
    [Theory]
    [InlineData(375, "candidate")]
    [InlineData(1440, "company")]
    public async Task SettingsPersistAcrossViewsAndRecoverFromFailedSave(int width, string role)
    {
        await using var context = await fixture.CreateContextAsync();
        var page = await context.NewPageAsync();
        await page.SetViewportSizeAsync(width, 800);
        var user = new { id = Guid.NewGuid(), email = "test@example.cz", firstName = "Jan", lastName = "Novák", role };
        await page.RouteAsync("**/api/auth/login", r => r.FulfillAsync(new()
        {
            Json = new { accessToken = "test", expiresAt = DateTimeOffset.UtcNow.AddHours(1), user }
        }));
        await page.RouteAsync("**/api/account", r => r.FulfillAsync(new() { Json = user }));
        await page.RouteAsync("**/api/companies", r => r.FulfillAsync(new() { Json = Array.Empty<object>() }));
        await page.RouteAsync("**/api/notifications/unread-count", r => r.FulfillAsync(new() { Json = 0 }));
        await page.RouteAsync(new System.Text.RegularExpressions.Regex("/api/notifications[?]"), r => r.FulfillAsync(new() { Json = Array.Empty<object>() }));
        var data = """{"chat":true,"applications":true,"interviews":true,"team":true,"reminder24Hours":true,"reminder1Hour":true,"firstReminderMinutes":1440,"secondReminderMinutes":60}""";
        var failOnce = true;
        await page.RouteAsync("**/api/notifications/preferences", async route =>
        {
            if (route.Request.Method == "GET")
                await route.FulfillAsync(new() { Body = data, ContentType = "application/json" });
            else if (failOnce)
            {
                failOnce = false;
                await route.FulfillAsync(new() { Status = 503 });
            }
            else
            {
                data = route.Request.PostData!;
                await route.FulfillAsync(new() { Status = 204 });
            }
        });

        await PortalUiHelpers.LoginViaUiAsync(page, user.email);
        var settings = page.GetByRole(AriaRole.Link, new() { Name = "Nastavení oznámení", Exact = true });
        await settings.ClickAsync();
        var backToAccount = page.Locator(".back-nav a");
        await Expect(backToAccount).ToHaveTextAsync("Zpět na můj účet");
        await backToAccount.ClickAsync();
        await Expect(settings).ToBeVisibleAsync();
        await settings.ClickAsync();
        var chat = page.GetByRole(AriaRole.Switch, new() { Name = "Zprávy v chatu" });
        var save = page.GetByRole(AriaRole.Button, new() { Name = "Uložit nastavení" });
        await Expect(chat).ToBeCheckedAsync();
        await Expect(page.Locator("main [role=switch]")).ToHaveCountAsync(role == "company" ? 6 : 5);
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
        var hours = page.GetByLabel("První připomínka – hodiny");
        var minutes = page.GetByLabel("První připomínka – minuty");
        await Expect(hours).ToHaveValueAsync("24");
        await hours.FillAsync("1");
        await Expect(page.Locator("main [role=alert]")).ToContainTextAsync("dva různé časy");
        await Expect(save).ToBeDisabledAsync();
        await hours.FillAsync("2");
        await minutes.FillAsync("30");
        await chat.ClickAsync();
        await save.ClickAsync();
        await Expect(page.Locator("main [role=alert]")).ToBeVisibleAsync();
        await Expect(chat).Not.ToBeCheckedAsync();
        await save.ClickAsync();
        await Expect(page.Locator("main [role=status]")).ToContainTextAsync("uložené");
        await page.Locator("main [role=status] a").ClickAsync();
        await Expect(settings).ToBeVisibleAsync();
        await page.Locator(".notification-bell").ClickAsync();
        await page.Locator("#notification-preview .settings").ClickAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "Všechna oznámení" }).ClickAsync();
        await page.Locator("main a[href='notifications/settings']").ClickAsync();
        await Expect(chat).Not.ToBeCheckedAsync();
        await Expect(hours).ToHaveValueAsync("2");
        await Expect(minutes).ToHaveValueAsync("30");
        await page.GetByText("Obnovit výchozí").ClickAsync();
        await Expect(hours).ToHaveValueAsync("24");
        await Expect(minutes).ToHaveValueAsync("0");
        await Expect(chat).ToBeCheckedAsync();
        await Expect(save).ToBeEnabledAsync();
    }

    [Theory]
    [InlineData(375, 640)]
    [InlineData(1440, 900)]
    public async Task BellPreviewsWithoutReadingAndSharesReadStateWithInbox(int width, int height)
    {
        await using var context = await fixture.CreateContextAsync();
        var page = await context.NewPageAsync();
        await page.SetViewportSizeAsync(width, height);
        var user = new { id = Guid.NewGuid(), email = "test@example.cz", firstName = "Jan", lastName = "Novák", role = "candidate" };
        await page.RouteAsync("**/api/auth/login", r => r.FulfillAsync(new()
        {
            Json = new { accessToken = "test", expiresAt = DateTimeOffset.UtcNow.AddHours(1), user }
        }));
        await page.RouteAsync("**/api/account", r => r.FulfillAsync(new() { Json = user }));
        var ready = new TaskCompletionSource<IWebSocketRoute>(TaskCreationOptions.RunContinuationsAsynchronously);
        await page.RouteAsync("**/hubs/notifications/negotiate**", r => r.FulfillAsync(new()
        {
            Json = new
            {
                negotiateVersion = 1, connectionId = "test", connectionToken = "test",
                availableTransports = new[] { new { transport = "WebSockets", transferFormats = new[] { "Text", "Binary" } } }
            }
        }));
        await page.RouteWebSocketAsync(new System.Text.RegularExpressions.Regex("/hubs/notifications"), socket =>
            socket.OnMessage(_ =>
            {
                if (ready.Task.IsCompleted) return;
                socket.Send("{}\u001e");
                ready.TrySetResult(socket);
            }));
        const string changed = "{\"type\":1,\"target\":\"NotificationsChanged\",\"arguments\":[]}\u001e";
        var ids = Enumerable.Range(0, 6).Select(_ => Guid.NewGuid()).ToArray();
        var read = new HashSet<Guid>();
        var chatCount = 1;
        await page.RouteAsync(new System.Text.RegularExpressions.Regex("/api/notifications"), async route =>
        {
            var uri = new Uri(route.Request.Url);
            if (uri.AbsolutePath.EndsWith("/unread-count"))
                await route.FulfillAsync(new() { Json = ids.Length - read.Count });
            else if (route.Request.Method == "PUT")
            {
                if (uri.AbsolutePath.EndsWith("/read-all")) read.UnionWith(ids);
                else read.Add(Guid.Parse(uri.Segments[^2].TrimEnd('/')));
                await route.FulfillAsync(new() { Status = 204 });
            }
            else
            {
                var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
                var unread = bool.Parse(query["unreadOnly"]!);
                var rows = ids.Where(id => !unread || !read.Contains(id)).Take(int.Parse(query["limit"]!))
                    .Select(id => new { id, title = id == ids[0] && chatCount > 1 ? $"{chatCount} nové zprávy v chatu" : "Nová zpráva v chatu",
                        conversationId = id, chatMessageCount = id == ids[0] ? chatCount : 1, context = "Vývojář · Firma",
                        createdAt = DateTimeOffset.UtcNow, isRead = read.Contains(id), applicationId = id });
                await route.FulfillAsync(new() { Json = rows.ToArray() });
            }
        });

        await PortalUiHelpers.LoginViaUiAsync(page, user.email);
        var bell = page.Locator(".notification-bell");
        var preview = page.Locator("#notification-preview");
        await Expect(bell).ToHaveTextAsync("6");
        await bell.ClickAsync();
        await Expect(preview.Locator(".unread")).ToHaveCountAsync(5);
        Assert.Empty(read);
        var socket = await ready.Task.WaitAsync(TimeSpan.FromSeconds(8));
        chatCount = 3;
        socket.Send(changed);
        await Expect(preview.GetByText("3 nové zprávy v chatu")).ToBeVisibleAsync();
        await Expect(preview.Locator(".notice")).ToHaveCountAsync(5);
        await Expect(bell).ToHaveTextAsync("6");
        read.Add(ids[0]);
        socket.Send(changed);
        await Expect(bell).ToHaveTextAsync("5");
        await Expect(preview.Locator(".unread")).ToHaveCountAsync(4);
        read.Clear();
        socket.Send(changed);
        await Expect(preview.Locator(".unread")).ToHaveCountAsync(5);
        var bounds = (await preview.BoundingBoxAsync())!;
        Assert.InRange(bounds.X, 0, width - bounds.Width);
        Assert.InRange(bounds.Y, 0, height - bounds.Height);
        await page.Keyboard.PressAsync("Escape");
        await Expect(preview).ToBeHiddenAsync();
        await Expect(bell).ToBeFocusedAsync();
        await bell.ClickAsync();
        await page.Mouse.ClickAsync(2, 130);
        await Expect(preview).ToBeHiddenAsync();

        await bell.ClickAsync();
        await preview.Locator(".mark").First.ClickAsync();
        await Expect(bell).ToHaveTextAsync("5");
        await Expect(preview.Locator(".unread")).ToHaveCountAsync(4);
        Assert.EndsWith("/account", page.Url);
        await preview.GetByText("Všechna oznámení").ClickAsync();
        await Expect(preview).ToBeHiddenAsync();
        await Expect(page.Locator(".inbox .notice")).ToHaveCountAsync(6);
        read.Add(ids[1]);
        socket.Send(changed);
        await Expect(page.Locator(".inbox .unread")).ToHaveCountAsync(4);
        read.Remove(ids[1]);
        socket.Send(changed);
        await Expect(page.Locator(".inbox .unread")).ToHaveCountAsync(5);
        await page.GetByText("Nepřečtená", new() { Exact = true }).ClickAsync();
        await Expect(page.Locator(".inbox .notice")).ToHaveCountAsync(5);
        await page.Locator(".inbox .mark").First.ClickAsync();
        await Expect(page.Locator(".inbox .notice")).ToHaveCountAsync(4);
        await page.GetByText("Označit vše jako přečtené").ClickAsync();
        await Expect(page.Locator(".inbox")).ToContainTextAsync("Všechna oznámení jsou přečtená.");
        await Expect(bell).ToHaveTextAsync("");
        await bell.ClickAsync();
        await preview.Locator(".detail").First.ClickAsync();
        await page.WaitForURLAsync($"**/applications/{ids[0]}");
        await Expect(preview).ToBeHiddenAsync();
    }
}
