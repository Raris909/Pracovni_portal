using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Portal.E2E.Tests;

[Collection(E2ECollection.Name)]
public sealed class ValidationThemeAndResponsiveE2ETests(PlaywrightFixture fixture)
{
    [Fact]
    public async Task RegisterForm_ValidatesPasswordPolicyEmailMismatch_AndDuplicateEmail()
    {
        var existingEmail = PortalUiHelpers.UniqueEmail("dup-reg");
        using var seeder = new PortalApiSeeder(fixture.BaseUrl);
        await seeder.RegisterAsync(existingEmail, "Existujici", "Uzivatel", "candidate");

        await using var context = await fixture.CreateContextAsync();
        var page = await context.NewPageAsync();
        await PortalUiHelpers.OpenAppAsync(page, "/register");

        await page.FillAsync("#first-name", "Test");
        await page.FillAsync("#last-name", "Validace");
        await page.FillAsync("#email", "neplatny-email");
        await page.FillAsync("#password", "kratke");
        await page.FillAsync("#confirm-password", "jine-heslo");
        await page.GetByRole(AriaRole.Button, new() { Name = "Vytvořit účet" }).ClickAsync();

        await Expect(page.Locator("#email-error")).ToContainTextAsync("E-mail musí být v platném formátu");
        await Expect(page.Locator("#password-error")).ToContainTextAsync("Heslo musí mít 12 až 128 znaků.");
        await Expect(page.Locator("#confirm-password-error")).ToContainTextAsync("Zadaná hesla se neshodují.");

        await page.FillAsync("#email", existingEmail);
        await page.FillAsync("#password", "jenmalapismena");
        await page.FillAsync("#confirm-password", "jenmalapismena");
        await page.GetByRole(AriaRole.Button, new() { Name = "Vytvořit účet" }).ClickAsync();

        await Expect(page.Locator("#password-error")).ToContainTextAsync("velké písmeno");
        await Expect(page.Locator("#password-error")).ToContainTextAsync("číslici");
        await Expect(page.Locator("#password-error")).ToContainTextAsync("speciální znak");

        await page.FillAsync("#password", PortalUiHelpers.StrongPassword);
        await page.FillAsync("#confirm-password", PortalUiHelpers.StrongPassword);
        await page.GetByRole(AriaRole.Button, new() { Name = "Vytvořit účet" }).ClickAsync();
        await Expect(page.Locator("p[role='alert']")).ToContainTextAsync("E-mail je již registrován.");
    }

    [Fact]
    public async Task ThemeSwitch_TogglesDarkAndLightMode_AndPersistsInLocalStorage()
    {
        await using var context = await fixture.CreateContextAsync();
        var page = await context.NewPageAsync();
        await PortalUiHelpers.OpenAppAsync(page, "/");

        var toggleLabel = page.Locator("label.theme-switch");
        await Expect(toggleLabel).ToBeVisibleAsync();

        await toggleLabel.ClickAsync();
        var themeAfterFirstClick = await page.EvaluateAsync<string>("() => document.documentElement.dataset.theme");
        Assert.True(themeAfterFirstClick is "dark" or "light");

        var storedAfterFirst = await page.EvaluateAsync<string?>("() => localStorage.getItem('portal.theme')");
        Assert.Equal(themeAfterFirstClick, storedAfterFirst);

        await page.ReloadAsync(new PageReloadOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Expect(page.Locator(".loading-progress")).ToBeHiddenAsync(new() { Timeout = 30_000 });
        var themeAfterReload = await page.EvaluateAsync<string>("() => document.documentElement.dataset.theme");
        Assert.Equal(themeAfterFirstClick, themeAfterReload);

        await toggleLabel.ClickAsync();
        var themeAfterSecondClick = await page.EvaluateAsync<string>("() => document.documentElement.dataset.theme");
        Assert.NotEqual(themeAfterFirstClick, themeAfterSecondClick);
    }

    [Fact]
    public async Task MobileViewport_TogglesNavigationMenuAndFilters_AndUnknownRouteShowsNotFound()
    {
        await using var context = await fixture.Browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = fixture.BaseUrl,
            IgnoreHTTPSErrors = true,
            Locale = "cs-CZ",
            ViewportSize = new ViewportSize { Width = 390, Height = 844 }
        });

        var page = await context.NewPageAsync();
        await PortalUiHelpers.OpenAppAsync(page, "/");

        var menuToggle = page.Locator("button.menu-toggle");
        await Expect(menuToggle).ToBeVisibleAsync();
        await Expect(menuToggle).ToHaveAttributeAsync("aria-expanded", "false");

        await menuToggle.ClickAsync();
        await Expect(menuToggle).ToHaveAttributeAsync("aria-expanded", "true");
        await Expect(page.Locator("#primary-nav")).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-open"));

        var filterToggle = page.Locator("button.filter-toggle");
        await Expect(filterToggle).ToBeVisibleAsync();
        await Expect(filterToggle).ToHaveAttributeAsync("aria-expanded", "false");

        await filterToggle.ClickAsync();
        await Expect(filterToggle).ToHaveAttributeAsync("aria-expanded", "true");
        await Expect(page.Locator("#job-filters")).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-open"));

        await PortalUiHelpers.OpenAppAsync(page, "/neexistujici-stranka-e2e");
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Stránka nenalezena" })).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "Zpět na nabídky" }).ClickAsync();
        await Expect(page.Locator(".catalog-banner")).ToBeVisibleAsync();
    }
}
