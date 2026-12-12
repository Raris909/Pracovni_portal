using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Portal.E2E.Tests;

internal static class PortalUiHelpers
{
    public const string StrongPassword = "Silne-Heslo-2026!";

    public static string UniqueEmail(string prefix) =>
        $"{prefix}-{Guid.NewGuid():N}@e2e.example.cz";

    public static async Task OpenAppAsync(IPage page, string path = "/")
    {
        await page.GotoAsync(path, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Expect(page.Locator(".loading-progress")).ToBeHiddenAsync(new() { Timeout = 30_000 });
        await Expect(page.Locator("main#main-content")).ToBeVisibleAsync(new() { Timeout = 15_000 });
    }

    public static async Task RegisterViaUiAsync(
        IPage page,
        string email,
        string firstName,
        string lastName,
        string role,
        string password = StrongPassword)
    {
        await OpenAppAsync(page, "/register");
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Registrace" })).ToBeVisibleAsync();

        await page.FillAsync("#first-name", firstName);
        await page.FillAsync("#last-name", lastName);
        await page.FillAsync("#email", email);
        await page.FillAsync("#password", password);
        await page.FillAsync("#confirm-password", password);
        await page.SelectOptionAsync("#role", role);

        await page.GetByRole(AriaRole.Button, new() { Name = "Vytvořit účet" }).ClickAsync();

        await page.WaitForURLAsync(new Regex("/account$"));
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Můj účet" })).ToBeVisibleAsync();
    }

    public static async Task LoginViaUiAsync(IPage page, string email, string password = StrongPassword)
    {
        await OpenAppAsync(page, "/login");
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Přihlášení" })).ToBeVisibleAsync();

        await page.FillAsync("#email", email);
        await page.FillAsync("#password", password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Přihlásit se" }).ClickAsync();
    }

    public static FilePayload CreateValidPdfPayload(string fileName, string text = "Jan Novak - Senior .NET Developer") =>
        new()
        {
            Name = fileName,
            MimeType = "application/pdf",
            Buffer = Encoding.UTF8.GetBytes($"%PDF-1.7\n% E2E test PDF\n{text}\n%%EOF")
        };
}
