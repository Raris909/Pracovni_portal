using System.Collections.Concurrent;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Portal.Api.Applications;
using Portal.Api.Auth;
using Portal.Contracts.Applications;
using Portal.Contracts.Auth;
using Portal.Contracts.Chat;
using Portal.Contracts.Companies;
using Portal.Contracts.Jobs;
using Portal.Contracts.Notifications;

namespace Portal.IntegrationTests;

public sealed class ChatTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    private const string Password = "Valid-password-123!";

    [Fact]
    public async Task PreferencesArePrivateAndMutedMessagesDoNotChangeAnExistingGroup()
    {
        const string url = "/api/notifications";
        const string preferences = url + "/preferences";
        using var anonymous = fixture.CreateClient();
        using var hr = fixture.CreateClient();
        using var candidate = fixture.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(preferences)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PutAsJsonAsync(preferences, new NotificationPreferences())).StatusCode);
        var ctx = await CreateApplicationConversationAsync(hr, candidate);
        var path = $"/api/chat/conversations/{ctx.ConversationId}/messages";
        Assert.Equal(new NotificationPreferences(), await candidate.GetFromJsonAsync<NotificationPreferences>(preferences));
        (await hr.PostAsJsonAsync(path, new SendChatMessageRequest("První"))).EnsureSuccessStatusCode();
        var original = Assert.Single((await candidate.GetFromJsonAsync<NotificationResponse[]>(url))!);
        var muted = new NotificationPreferences(Chat: false, Applications: false);
        (await candidate.PutAsJsonAsync(preferences, muted)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest, (await candidate.PutAsJsonAsync(preferences, new { chat = true })).StatusCode);
        Assert.Equal(muted, await candidate.GetFromJsonAsync<NotificationPreferences>(preferences));
        Assert.Equal(new NotificationPreferences(), await hr.GetFromJsonAsync<NotificationPreferences>(preferences));

        (await hr.PostAsJsonAsync(path, new SendChatMessageRequest("Druhá"))).EnsureSuccessStatusCode();
        await fixture.QueryAsync("UPDATE portal.applications SET status='in_progress' WHERE id=$1", ctx.ApplicationId);
        Assert.Equal(original, Assert.Single((await candidate.GetFromJsonAsync<NotificationResponse[]>(url))!));
        Assert.Equal(2, (await candidate.GetFromJsonAsync<ChatMessageResponse[]>(path))!.Length);
        (await candidate.PutAsJsonAsync(preferences, new NotificationPreferences())).EnsureSuccessStatusCode();
        (await hr.PostAsJsonAsync(path, new SendChatMessageRequest("Třetí"))).EnsureSuccessStatusCode();
        Assert.Equal(2, Assert.Single((await candidate.GetFromJsonAsync<NotificationResponse[]>(url))!).ChatMessageCount);
    }

    [Fact]
    public async Task NotificationHub_SyncsOnlyRecipientsAcrossDevicesAndStopsOnLogout()
    {
        using var hr = fixture.CreateClient();
        using var candidate = fixture.CreateClient();
        var ctx = await CreateApplicationConversationAsync(hr, candidate);
        const string path = "/hubs/notifications";
        await using var first = CreateHubConnection(ctx.CandidateToken, path);
        await using var second = CreateHubConnection(ctx.CandidateToken, path);
        await using var sender = CreateHubConnection(ctx.HrToken, path);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));

        static System.Threading.Channels.Channel<bool> Subscribe(HubConnection connection)
        {
            var events = System.Threading.Channels.Channel.CreateUnbounded<bool>();
            connection.On("NotificationsChanged", () => { events.Writer.TryWrite(true); });
            return events;
        }

        var firstEvents = Subscribe(first);
        var secondEvents = Subscribe(second);
        var senderEvents = Subscribe(sender);
        await Task.WhenAll(first.StartAsync(), second.StartAsync(), sender.StartAsync());
        // The initial event confirms group membership.
        await firstEvents.Reader.ReadAsync(timeout.Token);
        await secondEvents.Reader.ReadAsync(timeout.Token);
        await senderEvents.Reader.ReadAsync(timeout.Token);

        (await hr.PostAsJsonAsync($"/api/chat/conversations/{ctx.ConversationId}/messages",
            new SendChatMessageRequest("Nová zpráva"))).EnsureSuccessStatusCode();
        await firstEvents.Reader.ReadAsync(timeout.Token);
        await secondEvents.Reader.ReadAsync(timeout.Token);
        Assert.Equal(1, await candidate.GetFromJsonAsync<int>("/api/notifications/unread-count"));
        // A second message updates the group without changing the badge count.
        (await hr.PostAsJsonAsync($"/api/chat/conversations/{ctx.ConversationId}/messages",
            new SendChatMessageRequest("Druhá zpráva"))).EnsureSuccessStatusCode();
        await firstEvents.Reader.ReadAsync(timeout.Token);
        await secondEvents.Reader.ReadAsync(timeout.Token);
        Assert.Equal(1, await candidate.GetFromJsonAsync<int>("/api/notifications/unread-count"));
        (await candidate.PutAsync("/api/notifications/read-all", null)).EnsureSuccessStatusCode();
        await firstEvents.Reader.ReadAsync(timeout.Token);
        await secondEvents.Reader.ReadAsync(timeout.Token);
        Assert.Equal(0, await candidate.GetFromJsonAsync<int>("/api/notifications/unread-count"));
        Assert.False(senderEvents.Reader.TryRead(out _));

        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        first.Closed += _ => { closed.TrySetResult(); return Task.CompletedTask; };
        (await candidate.PostAsync("/api/auth/logout", null)).EnsureSuccessStatusCode();
        await closed.Task.WaitAsync(timeout.Token);
    }

    [Fact]
    public async Task ChatNotificationsGroupPerRecipientAndResetAfterReading()
    {
        using var hr = fixture.CreateClient();
        using var candidate = fixture.CreateClient();
        var ctx = await CreateApplicationConversationAsync(hr, candidate);
        const string url = "/api/notifications";
        var path = $"/api/chat/conversations/{ctx.ConversationId}/messages";
        async Task SendAsync(HttpClient client)
        {
            using var response = await client.PostAsJsonAsync(path, new SendChatMessageRequest("Obsah zprávy"));
            response.EnsureSuccessStatusCode();
        }

        await SendAsync(hr);
        var first = Assert.Single((await candidate.GetFromJsonAsync<NotificationResponse[]>(url))!);
        Assert.Equal(1, first.ChatMessageCount);
        await SendAsync(hr);
        var pair = Assert.Single((await candidate.GetFromJsonAsync<NotificationResponse[]>(url))!);
        Assert.Equal("2 nové zprávy v chatu", pair.Title);
        Assert.Equal(first.Id, pair.Id);
        Assert.True(pair.CreatedAt > first.CreatedAt);

        await Task.WhenAll(SendAsync(hr), SendAsync(hr), SendAsync(hr));
        var group = Assert.Single((await candidate.GetFromJsonAsync<NotificationResponse[]>($"{url}?unreadOnly=true"))!);
        Assert.Equal(5, group.ChatMessageCount);
        Assert.Equal("5 nových zpráv v chatu", group.Title);
        Assert.Equal(ctx.ConversationId, group.ConversationId);
        Assert.DoesNotContain("Obsah zprávy", group.Context);
        Assert.Equal(1, await candidate.GetFromJsonAsync<int>($"{url}/unread-count"));

        await SendAsync(candidate);
        await SendAsync(candidate);
        var hrItems = (await hr.GetFromJsonAsync<NotificationResponse[]>(url))!;
        Assert.Equal(2, hrItems.Length);
        Assert.Equal(2, hrItems[0].ChatMessageCount);
        Assert.Null(hrItems[1].ChatMessageCount);
        Assert.Equal("Nová přihláška", hrItems[1].Title);
        (await candidate.PutAsync($"{url}/{group.Id}/read", null)).EnsureSuccessStatusCode();
        Assert.Equal(0, await candidate.GetFromJsonAsync<int>($"{url}/unread-count"));
        Assert.Equal(2, await hr.GetFromJsonAsync<int>($"{url}/unread-count"));
        Assert.Equal("5 zpráv v chatu", Assert.Single((await candidate.GetFromJsonAsync<NotificationResponse[]>(url))!).Title);

        await SendAsync(hr);
        var next = Assert.Single((await candidate.GetFromJsonAsync<NotificationResponse[]>(url))!);
        Assert.Equal(first.Id, next.Id);
        Assert.Equal(1, next.ChatMessageCount);
        Assert.False(next.IsRead);
        (await candidate.PutAsync($"{url}/read-all", null)).EnsureSuccessStatusCode();
        await SendAsync(hr);
        Assert.Equal(1, Assert.Single((await candidate.GetFromJsonAsync<NotificationResponse[]>(url))!).ChatMessageCount);
    }

    [Fact]
    public async Task NotificationsArePrivateAndReadStatePersists()
    {
        using var hr = fixture.CreateClient();
        using var candidate = fixture.CreateClient();
        using var anonymous = fixture.CreateClient();
        var ctx = await CreateApplicationConversationAsync(hr, candidate);
        const string url = "/api/notifications";
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(url)).StatusCode);
        var item = Assert.Single((await hr.GetFromJsonAsync<NotificationResponse[]>(url))!);
        Assert.Equal(ctx.ApplicationId, item.ApplicationId);
        Assert.False(item.IsRead);
        Assert.Equal(HttpStatusCode.NotFound, (await candidate.PutAsync($"{url}/{item.Id}/read", null)).StatusCode);
        Assert.Equal(1, await hr.GetFromJsonAsync<int>($"{url}/unread-count"));
        Assert.Equal(HttpStatusCode.NoContent, (await hr.PutAsync($"{url}/{item.Id}/read", null)).StatusCode);
        Assert.True(Assert.Single((await hr.GetFromJsonAsync<NotificationResponse[]>(url))!).IsRead);
        Assert.Empty((await hr.GetFromJsonAsync<NotificationResponse[]>($"{url}?unreadOnly=true"))!);

        (await hr.PostAsJsonAsync($"/api/chat/conversations/{ctx.ConversationId}/messages",
            new SendChatMessageRequest("Dobrý den"))).EnsureSuccessStatusCode();
        Assert.Equal(0, await hr.GetFromJsonAsync<int>($"{url}/unread-count"));
        var message = Assert.Single((await candidate.GetFromJsonAsync<NotificationResponse[]>(url))!);
        Assert.Equal(ctx.ConversationId, message.ConversationId);
        Assert.Equal(HttpStatusCode.NoContent, (await candidate.PutAsync($"{url}/read-all", null)).StatusCode);
        Assert.Equal(0, await candidate.GetFromJsonAsync<int>($"{url}/unread-count"));

        await fixture.QueryAsync("UPDATE portal.job_offers SET status='closed' WHERE company_id=$1", ctx.CompanyId);
        var latest = Assert.Single((await candidate.GetFromJsonAsync<NotificationResponse[]>($"{url}?limit=1"))!);
        Assert.Equal("Firma ukončila příjem přihlášek", latest.Title);
        Assert.Equal(ctx.ApplicationId, latest.ApplicationId);
        Assert.Equal(latest.Id, Assert.Single((await candidate.GetFromJsonAsync<NotificationResponse[]>($"{url}?unreadOnly=true"))!).Id);
    }

    [Fact]
    public async Task CandidateAndHrCanExchangeMessagesViaRestAndReadHistory()
    {
        using var hr = fixture.CreateClient();
        using var candidate = fixture.CreateClient();
        var ctx = await CreateApplicationConversationAsync(hr, candidate);

        var candidateConvs = (await candidate.GetFromJsonAsync<ChatConversationResponse[]>("/api/chat/conversations"))!;
        var hrConvs = (await hr.GetFromJsonAsync<ChatConversationResponse[]>("/api/chat/conversations"))!;
        Assert.Contains(candidateConvs, c => c.Id == ctx.ConversationId && c.ApplicationId == ctx.ApplicationId);
        Assert.Contains(hrConvs, c => c.Id == ctx.ConversationId && c.ApplicationId == ctx.ApplicationId);

        var byApp = await hr.GetFromJsonAsync<ChatConversationResponse>(
            $"/api/chat/applications/{ctx.ApplicationId}/conversation");
        Assert.NotNull(byApp);
        Assert.Equal(ctx.ConversationId, byApp.Id);

        Assert.Equal(HttpStatusCode.BadRequest,
            (await candidate.PostAsJsonAsync(
                $"/api/chat/conversations/{ctx.ConversationId}/messages",
                new SendChatMessageRequest("   "))).StatusCode);

        var firstResp = await candidate.PostAsJsonAsync(
            $"/api/chat/conversations/{ctx.ConversationId}/messages",
            new SendChatMessageRequest("Dobrý den, děkuji za možnost se přihlásit."));
        Assert.Equal(HttpStatusCode.Created, firstResp.StatusCode);
        var firstMsg = (await firstResp.Content.ReadFromJsonAsync<ChatMessageResponse>())!;
        Assert.Equal(ctx.CandidateUser.Id, firstMsg.SenderId);
        Assert.Equal("Dobrý den, děkuji za možnost se přihlásit.", firstMsg.Content);

        var secondResp = await hr.PostAsJsonAsync(
            $"/api/chat/conversations/{ctx.ConversationId}/messages",
            new SendChatMessageRequest("Dobrý den, brzy se ozveme s termínem pohovoru."));
        Assert.Equal(HttpStatusCode.Created, secondResp.StatusCode);
        var secondMsg = (await secondResp.Content.ReadFromJsonAsync<ChatMessageResponse>())!;
        Assert.Equal(ctx.HrUser.Id, secondMsg.SenderId);

        var history = (await candidate.GetFromJsonAsync<ChatMessageResponse[]>(
            $"/api/chat/conversations/{ctx.ConversationId}/messages"))!;
        Assert.Equal(2, history.Length);
        Assert.Equal(firstMsg.Id, history[0].Id);
        Assert.Equal(secondMsg.Id, history[1].Id);

        var updatedConv = (await candidate.GetFromJsonAsync<ChatConversationResponse>(
            $"/api/chat/applications/{ctx.ApplicationId}/conversation"))!;
        Assert.Equal(secondMsg.Content, updatedConv.LastMessage);
        Assert.NotNull(updatedConv.LastMessageAt);
    }

    [Fact]
    public async Task HistoryReturnsTheLatestWindowInChronologicalOrder()
    {
        using var hr = fixture.CreateClient();
        using var candidate = fixture.CreateClient();
        var ctx = await CreateApplicationConversationAsync(hr, candidate);
        var path = $"/api/chat/conversations/{ctx.ConversationId}/messages";

        await fixture.QueryAsync("""
            INSERT INTO portal.chat_messages (conversation_id, sender_user_id, body, sent_at)
            SELECT $1, $2, 'Zpráva ' || number, TIMESTAMPTZ '2000-01-01 00:00:00+00' + number * INTERVAL '1 second'
            FROM generate_series(1, 105) AS messages(number);
            """, ctx.ConversationId, ctx.CandidateUser.Id);

        var history = (await hr.GetFromJsonAsync<ChatMessageResponse[]>(path))!;
        Assert.Equal(Enumerable.Range(6, 100).Select(number => $"Zpráva {number}"), history.Select(message => message.Content));

        using var send = await candidate.PostAsJsonAsync(path, new SendChatMessageRequest("Nová zpráva"));
        Assert.Equal(HttpStatusCode.Created, send.StatusCode);

        var refreshed = (await hr.GetFromJsonAsync<ChatMessageResponse[]>($"{path}?limit=100"))!;
        Assert.Equal(Enumerable.Range(7, 99).Select(number => $"Zpráva {number}").Append("Nová zpráva"),
            refreshed.Select(message => message.Content));

        var before = Uri.EscapeDataString("2000-01-01T01:01:43+01:00");
        var older = (await hr.GetFromJsonAsync<ChatMessageResponse[]>($"{path}?limit=3&before={before}"))!;
        Assert.Equal(new[] { "Zpráva 100", "Zpráva 101", "Zpráva 102" }, older.Select(message => message.Content));
    }

    [Fact]
    public async Task SignalRHub_DeliversMessagesInRealTimeAndPersistsToDatabase()
    {
        using var hr = fixture.CreateClient();
        using var candidate = fixture.CreateClient();
        var ctx = await CreateApplicationConversationAsync(hr, candidate);

        await using var hrHub = CreateHubConnection(ctx.HrToken);
        await using var candidateHub = CreateHubConnection(ctx.CandidateToken);

        var candidateReceived = new TaskCompletionSource<ChatMessageResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        var hrReceived = new TaskCompletionSource<ChatMessageResponse>(TaskCreationOptions.RunContinuationsAsynchronously);

        candidateHub.On<ChatMessageResponse>("ReceiveMessage", msg =>
        {
            if (msg.SenderId == ctx.HrUser.Id)
                candidateReceived.TrySetResult(msg);
        });
        hrHub.On<ChatMessageResponse>("ReceiveMessage", msg =>
        {
            if (msg.SenderId == ctx.CandidateUser.Id)
                hrReceived.TrySetResult(msg);
        });

        await hrHub.StartAsync();
        await candidateHub.StartAsync();

        await hrHub.InvokeAsync("JoinConversation", ctx.ConversationId.ToString());
        await candidateHub.InvokeAsync("JoinConversation", ctx.ConversationId.ToString());

        await hrHub.InvokeAsync("SendMessage", ctx.ConversationId.ToString(), "Ahoj přes SignalR!");
        var fromHub = await candidateReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(ctx.ConversationId, fromHub.ConversationId);
        Assert.Equal(ctx.HrUser.Id, fromHub.SenderId);
        Assert.Equal("Ahoj přes SignalR!", fromHub.Content);

        var restSend = await candidate.PostAsJsonAsync(
            $"/api/chat/conversations/{ctx.ConversationId}/messages",
            new SendChatMessageRequest("Odpověď přes REST API."));
        Assert.Equal(HttpStatusCode.Created, restSend.StatusCode);

        var fromRest = await hrReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(ctx.CandidateUser.Id, fromRest.SenderId);
        Assert.Equal("Odpověď přes REST API.", fromRest.Content);

        var persisted = (await hr.GetFromJsonAsync<ChatMessageResponse[]>(
            $"/api/chat/conversations/{ctx.ConversationId}/messages"))!;
        Assert.Equal(2, persisted.Length);
    }

    [Fact]
    public async Task OutsidersAndDeactivatedMembersAreDeniedViaRestAndSignalR()
    {
        using var hr = fixture.CreateClient();
        using var candidate = fixture.CreateClient();
        var ctx = await CreateApplicationConversationAsync(hr, candidate);

        using var outsiderCandidate = fixture.CreateClient();
        var outsiderAuth = await RegisterAsync(outsiderCandidate, UserRoles.Candidate);

        using var outsiderHr = fixture.CreateClient();
        await RegisterAsync(outsiderHr, UserRoles.Company);

        foreach (var outsider in new[] { outsiderCandidate, outsiderHr })
        {
            var convs = (await outsider.GetFromJsonAsync<ChatConversationResponse[]>("/api/chat/conversations"))!;
            Assert.DoesNotContain(convs, c => c.Id == ctx.ConversationId);
            Assert.Equal(HttpStatusCode.NotFound,
                (await outsider.GetAsync($"/api/chat/applications/{ctx.ApplicationId}/conversation")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound,
                (await outsider.GetAsync($"/api/chat/conversations/{ctx.ConversationId}/messages")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound,
                (await outsider.PostAsJsonAsync(
                    $"/api/chat/conversations/{ctx.ConversationId}/messages",
                    new SendChatMessageRequest("Neoprávněná zpráva"))).StatusCode);
        }

        await using var outsiderHub = CreateHubConnection(outsiderAuth.AccessToken);
        await outsiderHub.StartAsync();
        await Assert.ThrowsAsync<HubException>(() =>
            outsiderHub.InvokeAsync("JoinConversation", ctx.ConversationId.ToString()));
        await Assert.ThrowsAsync<HubException>(() =>
            outsiderHub.InvokeAsync("SendMessage", ctx.ConversationId.ToString(), "Hack"));

        await fixture.QueryAsync("UPDATE portal.company_members SET is_active = false WHERE user_id = $1", ctx.HrUser.Id);
        Assert.Equal(HttpStatusCode.NotFound,
            (await hr.GetAsync($"/api/chat/conversations/{ctx.ConversationId}/messages")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await hr.PostAsJsonAsync(
                $"/api/chat/conversations/{ctx.ConversationId}/messages",
                new SendChatMessageRequest("Po odebrání z firmy"))).StatusCode);

        using var anon = fixture.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/chat/conversations")).StatusCode);
    }

    [Fact]
    public async Task OpenChatReceivesNoMessagesWhileMembershipIsRevoked()
    {
        const string initialMessage = "Před odebráním členství";
        const string restoredMessage = "Po obnovení členství";
        using var owner = fixture.CreateClient();
        using var candidate = fixture.CreateClient();
        using var recruiter = fixture.CreateClient();
        var scenario = await CreateApplicationConversationAsync(owner, candidate);
        var recruiterAuth = await RegisterAsync(recruiter, UserRoles.Company);
        var membersPath = $"/api/companies/{scenario.CompanyId}/members";
        var membership = new AddCompanyMemberRequest { Email = recruiterAuth.User.Email };
        using var added = await owner.PostAsJsonAsync(membersPath, membership);
        Assert.Equal(HttpStatusCode.Created, added.StatusCode);
        var member = (await added.Content.ReadFromJsonAsync<CompanyMemberResponse>())!;

        await using var recruiterHub = CreateHubConnection(recruiterAuth.AccessToken);
        await using var candidateHub = CreateHubConnection(scenario.CandidateToken);
        var received = new ConcurrentQueue<string>();
        var initialReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var restoredReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        recruiterHub.On<ChatMessageResponse>("ReceiveMessage", message =>
        {
            received.Enqueue(message.Content);
            if (message.Content == initialMessage)
                initialReceived.TrySetResult();
            if (message.Content == restoredMessage)
                restoredReceived.TrySetResult();
        });

        var conversationId = scenario.ConversationId.ToString();
        await recruiterHub.StartAsync();
        await recruiterHub.InvokeAsync("JoinConversation", conversationId);
        await candidateHub.StartAsync();
        await candidateHub.InvokeAsync("JoinConversation", conversationId);
        await candidateHub.InvokeAsync("SendMessage", conversationId, initialMessage);
        await initialReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));

        using var removed = await owner.DeleteAsync($"{membersPath}/{member.Id}");
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);

        await candidateHub.InvokeAsync("SendMessage", conversationId, "Zpráva přes SignalR");
        using var sent = await candidate.PostAsJsonAsync(
            $"/api/chat/conversations/{conversationId}/messages", new SendChatMessageRequest("Zpráva přes REST"));
        Assert.Equal(HttpStatusCode.Created, sent.StatusCode);

        using var restored = await owner.PostAsJsonAsync(membersPath, membership);
        Assert.Equal(HttpStatusCode.Created, restored.StatusCode);
        await recruiterHub.InvokeAsync("JoinConversation", conversationId);
        await candidateHub.InvokeAsync("SendMessage", conversationId, restoredMessage);
        await restoredReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(new[] { initialMessage, restoredMessage }, received.ToArray());
    }

    [Fact]
    public async Task LogoutRevokesOnlyTheCurrentTokenAndClosesItsChatConnection()
    {
        using var hr = fixture.CreateClient();
        using var firstDevice = fixture.CreateClient();
        using var secondDevice = fixture.CreateClient();
        var scenario = await CreateApplicationConversationAsync(hr, firstDevice);
        using var login = await secondDevice.PostAsJsonAsync("/api/auth/login",
            new LoginRequest { Email = scenario.CandidateUser.Email, Password = Password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var secondAuth = (await login.Content.ReadFromJsonAsync<AuthResponse>())!;
        secondDevice.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", secondAuth.AccessToken);

        var conversationId = scenario.ConversationId.ToString();
        await using var firstHub = CreateHubConnection(scenario.CandidateToken);
        await using var secondHub = CreateHubConnection(secondAuth.AccessToken);
        var firstClosed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        firstHub.Closed += _ =>
        {
            firstClosed.TrySetResult();
            return Task.CompletedTask;
        };
        var secondReceived = new TaskCompletionSource<ChatMessageResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        secondHub.On<ChatMessageResponse>("ReceiveMessage", message => secondReceived.TrySetResult(message));

        await firstHub.StartAsync();
        await firstHub.InvokeAsync("JoinConversation", conversationId);
        await secondHub.StartAsync();
        await secondHub.InvokeAsync("JoinConversation", conversationId);

        using var logout = await firstDevice.PostAsync("/api/auth/logout", null);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        await firstClosed.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(HttpStatusCode.Unauthorized, (await firstDevice.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await firstDevice.PostAsync("/hubs/chat/negotiate?negotiateVersion=1", null)).StatusCode);
        Assert.Equal(scenario.CandidateUser, await secondDevice.GetFromJsonAsync<UserResponse>("/api/auth/me"));

        const string content = "Zpráva pro druhé zařízení";
        using var sent = await hr.PostAsJsonAsync(
            $"/api/chat/conversations/{conversationId}/messages", new SendChatMessageRequest(content));
        Assert.Equal(HttpStatusCode.Created, sent.StatusCode);
        Assert.Equal(content, (await secondReceived.Task.WaitAsync(TimeSpan.FromSeconds(5))).Content);
    }

    [Fact]
    public async Task ChatConnectionClosesWhenItsTokenExpires()
    {
        using var client = fixture.CreateClient();
        var auth = await RegisterAsync(client, UserRoles.Candidate);
        var settings = fixture.Services.GetRequiredService<IOptions<JwtOptions>>().Value;
        var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(settings.SigningKey));
        var token = new JwtSecurityToken(
            settings.Issuer,
            settings.Audience,
            [
                new Claim(JwtRegisteredClaimNames.Sub, auth.User.Id.ToString()),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
            ],
            expires: DateTime.UtcNow.AddSeconds(5),
            signingCredentials: new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256));

        await using var hub = CreateHubConnection(new JwtSecurityTokenHandler().WriteToken(token));
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.Closed += _ =>
        {
            closed.TrySetResult();
            return Task.CompletedTask;
        };

        await hub.StartAsync();
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal(HubConnectionState.Disconnected, hub.State);
    }

    private HubConnection CreateHubConnection(string accessToken, string path = "/hubs/chat") =>
        new HubConnectionBuilder()
            .WithUrl(new Uri(fixture.Server.BaseAddress, path), options =>
            {
                options.Transports = HttpTransportType.WebSockets;
                options.SkipNegotiation = true;
                options.WebSocketFactory = async (context, cancellationToken) =>
                {
                    var wsClient = fixture.Server.CreateWebSocketClient();
                    wsClient.ConfigureRequest = request =>
                    {
                        request.Headers.Authorization = $"Bearer {accessToken}";
                    };
                    return await wsClient.ConnectAsync(context.Uri, cancellationToken);
                };
            })
            .Build();

    private sealed record ChatScenario(
        UserResponse HrUser,
        string HrToken,
        UserResponse CandidateUser,
        string CandidateToken,
        Guid CompanyId,
        Guid ApplicationId,
        Guid ConversationId);

    private async Task<ChatScenario> CreateApplicationConversationAsync(HttpClient hr, HttpClient candidate)
    {
        var hrAuth = await RegisterAsync(hr, UserRoles.Company);
        var compResp = await hr.PostAsJsonAsync("/api/companies", new CreateCompanyRequest
        {
            Name = "Chat Company",
            CountryCode = "CZ"
        });
        Assert.Equal(HttpStatusCode.Created, compResp.StatusCode);
        var company = (await compResp.Content.ReadFromJsonAsync<CompanyMembershipResponse>())!;

        var jobResp = await hr.PostAsJsonAsync($"/api/companies/{company.Company.Id}/jobs", new JobOfferRequest
        {
            Title = "Chat Job",
            Description = "Popis pozice",
            Requirements = "C#",
            WorkMode = WorkModes.Remote,
            EmploymentType = EmploymentTypes.FullTime
        });
        Assert.Equal(HttpStatusCode.Created, jobResp.StatusCode);
        var job = (await jobResp.Content.ReadFromJsonAsync<JobOfferManagementResponse>())!;
        Assert.Equal(HttpStatusCode.OK, (await hr.PostAsync($"/api/companies/{company.Company.Id}/jobs/{job.Id}/publish", null)).StatusCode);

        var candAuth = await RegisterAsync(candidate, UserRoles.Candidate);
        await UploadCvAsync(candidate);
        var appResp = await candidate.PostAsJsonAsync(
            $"/api/jobs/{job.Id}/applications",
            new SubmitJobApplicationBodyRequest("Zájem o pozici"));
        Assert.Equal(HttpStatusCode.Created, appResp.StatusCode);
        var app = (await appResp.Content.ReadFromJsonAsync<SubmittedApplicationResult>())!;

        var detail = (await candidate.GetFromJsonAsync<CandidateApplicationDetailResponse>($"/api/applications/{app.Id}"))!;
        Assert.NotNull(detail.ConversationId);

        return new(hrAuth.User, hrAuth.AccessToken, candAuth.User, candAuth.AccessToken, company.Company.Id, app.Id, detail.ConversationId.Value);
    }

    private static async Task UploadCvAsync(HttpClient client)
    {
        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent("%PDF-1.7 chat-test"u8.ToArray());
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(fileContent, "file", "cv.pdf");

        var response = await client.PostAsync("/api/profile/cv?setAsCurrent=true", form);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private static async Task<AuthResponse> RegisterAsync(HttpClient client, string role)
    {
        var resp = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest
        {
            Email = $"{Guid.NewGuid():N}@example.com",
            Password = Password,
            ConfirmPassword = Password,
            FirstName = "Test",
            LastName = "User",
            Role = role
        });
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        var auth = (await resp.Content.ReadFromJsonAsync<AuthResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return auth;
    }
}
