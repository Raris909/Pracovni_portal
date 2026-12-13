using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Portal.E2E.Tests;

[Collection(E2ECollection.Name)]
public sealed class AuthSecurityAndTeamE2ETests(PlaywrightFixture fixture)
{
    [Fact]
    public async Task RoleIsolation_ProtectsCandidateAndCompanyRoutes()
    {
        await using var anonContext = await fixture.CreateContextAsync();
        var anonPage = await anonContext.NewPageAsync();
        await PortalUiHelpers.OpenAppAsync(anonPage, "/profile");
        await anonPage.WaitForURLAsync(new Regex("/login$"));

        await using var candidateContext = await fixture.CreateContextAsync();
        var candidatePage = await candidateContext.NewPageAsync();
        await PortalUiHelpers.RegisterViaUiAsync(
            candidatePage, PortalUiHelpers.UniqueEmail("sec-cand"), "Petr", "Svoboda", "candidate");

        await Expect(candidatePage.GetByRole(AriaRole.Link, new() { Name = "Můj profil" })).ToBeVisibleAsync();
        await Expect(candidatePage.GetByRole(AriaRole.Link, new() { Name = "Správa pozic" })).ToBeHiddenAsync();

        await using var companyContext = await fixture.CreateContextAsync();
        var companyPage = await companyContext.NewPageAsync();
        await PortalUiHelpers.RegisterViaUiAsync(
            companyPage, PortalUiHelpers.UniqueEmail("sec-hr"), "Lucie", "Králová", "company");

        await Expect(companyPage.GetByRole(AriaRole.Link, new() { Name = "Správa pozic" })).ToBeVisibleAsync();
        await Expect(companyPage.GetByRole(AriaRole.Link, new() { Name = "Moje přihlášky" })).ToBeHiddenAsync();
    }

    [Fact]
    public async Task CompanyOwner_CanAddChangeRoleAndRemoveHrTeamMember()
    {
        var ownerEmail = PortalUiHelpers.UniqueEmail("owner");
        var recruiterEmail = PortalUiHelpers.UniqueEmail("recruiter");
        var companyName = $"Team Corp {Guid.NewGuid():N}"[..18];

        await using var recruiterContext = await fixture.CreateContextAsync();
        var recruiterPage = await recruiterContext.NewPageAsync();
        await PortalUiHelpers.RegisterViaUiAsync(recruiterPage, recruiterEmail, "Karel", "Malý", "company");

        await using var ownerContext = await fixture.CreateContextAsync();
        var ownerPage = await ownerContext.NewPageAsync();
        await PortalUiHelpers.RegisterViaUiAsync(ownerPage, ownerEmail, "Anna", "Velká", "company");

        await ownerPage.GetByRole(AriaRole.Link, new() { Name = "Profil firmy" }).ClickAsync();
        await ownerPage.FillAsync("#name", companyName);
        await ownerPage.FillAsync("#country", "CZ");
        await ownerPage.GetByRole(AriaRole.Button, new() { Name = "Založit firmu" }).ClickAsync();
        await Expect(ownerPage.Locator("p[role='status']")).ToContainTextAsync("Firma byla úspěšně založena.");

        await ownerPage.Locator("tbody tr", new() { HasTextString = companyName })
            .GetByRole(AriaRole.Link, new() { Name = "HR Tým" }).ClickAsync();
        await Expect(ownerPage.GetByRole(AriaRole.Heading, new() { Name = "Správa HR týmu" })).ToBeVisibleAsync();

        await ownerPage.FillAsync("#invite-email", recruiterEmail);
        await ownerPage.SelectOptionAsync("#invite-role", "recruiter");
        await ownerPage.GetByRole(AriaRole.Button, new() { Name = "Přidat člena" }).ClickAsync();
        await Expect(ownerPage.Locator("p[role='status']")).ToContainTextAsync("Člen byl úspěšně přidán do týmu.");

        var memberRow = ownerPage.Locator("tbody tr", new() { HasTextString = recruiterEmail });
        await Expect(memberRow).ToBeVisibleAsync();

        await memberRow.Locator("select").SelectOptionAsync("admin");
        await Expect(ownerPage.Locator("p[role='status']")).ToContainTextAsync("Role člena byla upravena.");

        await recruiterPage.GetByRole(AriaRole.Link, new() { Name = "Profil firmy" }).ClickAsync();
        await Expect(recruiterPage.Locator("tbody tr", new() { HasTextString = companyName })).ToContainTextAsync("admin");

        await memberRow.GetByRole(AriaRole.Button, new() { Name = "Odebrat" }).ClickAsync();
        await Expect(ownerPage.Locator("p[role='status']")).ToContainTextAsync("Člen byl odebrán z týmu.");
        await Expect(memberRow).ToBeHiddenAsync();
    }

    [Fact]
    public async Task LastOwnerMustChooseSuccessorBeforeDeactivation()
    {
        using var seeder = new PortalApiSeeder(fixture.BaseUrl);
        var ownerEmail = PortalUiHelpers.UniqueEmail("owner");
        var successorEmail = PortalUiHelpers.UniqueEmail("successor");
        var owner = await seeder.RegisterAsync(ownerEmail, "Anna", "Nová", "company");
        var company = await seeder.CreateCompanyAsync(owner.AccessToken, "Předání firmy");
        await seeder.RegisterAsync(successorEmail, "Petr", "Nový", "company");
        var successor = await seeder.AddCompanyMemberAsync(owner.AccessToken, company.Company.Id, successorEmail);

        await using var context = await fixture.CreateContextAsync();
        var page = await context.NewPageAsync();
        await PortalUiHelpers.LoginViaUiAsync(page, ownerEmail, PortalUiHelpers.StrongPassword);
        await page.FillAsync("#deactivate-password", PortalUiHelpers.StrongPassword);
        await page.GetByLabel("Rozumím, že deaktivací účtu ztratím přístup k tomuto účtu.").CheckAsync();
        var submit = page.GetByRole(AriaRole.Button, new() { Name = "Deaktivovat účet" });
        var select = page.GetByLabel("Nový vlastník firmy Předání firmy");
        await Expect(select).ToBeVisibleAsync();
        await Expect(submit).ToBeDisabledAsync();
        await select.SelectOptionAsync(successor.Id.ToString());
        await submit.ClickAsync();
        await page.WaitForURLAsync(new Regex("/login$"));
        await PortalUiHelpers.LoginViaUiAsync(page, successorEmail, PortalUiHelpers.StrongPassword);
        await page.GetByRole(AriaRole.Link, new() { Name = "Profil firmy" }).ClickAsync();
        await Expect(page.Locator("tbody tr", new() { HasTextString = "Předání firmy" })).ToContainTextAsync("owner");
    }

    [Fact]
    public async Task AccountLifecycle_UpdateInfoChangePasswordAndDeactivate()
    {
        var email = PortalUiHelpers.UniqueEmail("account");
        const string newPassword = "Nove-Silne-Heslo-2026!";

        await using var context = await fixture.CreateContextAsync();
        var page = await context.NewPageAsync();
        await PortalUiHelpers.RegisterViaUiAsync(page, email, "Tomáš", "Kučera", "candidate");

        await page.FillAsync("#account-first-name", "Tomášek");
        await page.FillAsync("#account-phone", "+420602333444");
        await page.GetByRole(AriaRole.Button, new() { Name = "Uložit změny" }).ClickAsync();
        await Expect(page.Locator("p[role='status']", new() { HasTextString = "Osobní údaje byly úspěšně uloženy." })).ToBeVisibleAsync();

        await page.FillAsync("#current-password", PortalUiHelpers.StrongPassword);
        await page.FillAsync("#new-password", newPassword);
        await page.FillAsync("#confirm-new-password", newPassword);
        await page.GetByRole(AriaRole.Button, new() { Name = "Změnit heslo" }).ClickAsync();
        await Expect(page.Locator("p[role='status']", new() { HasTextString = "Heslo bylo úspěšně změněno." })).ToBeVisibleAsync();

        await page.GetByRole(AriaRole.Button, new() { Name = "Odhlásit se" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = "Přihlásit se" })).ToBeVisibleAsync();

        await PortalUiHelpers.LoginViaUiAsync(page, email, PortalUiHelpers.StrongPassword);
        await Expect(page.Locator("p[role='alert']")).ToContainTextAsync("Nesprávný e-mail nebo heslo.");

        await page.FillAsync("#password", newPassword);
        await page.GetByRole(AriaRole.Button, new() { Name = "Přihlásit se" }).ClickAsync();
        await page.WaitForURLAsync(new Regex("/account$"));

        await page.FillAsync("#deactivate-password", newPassword);
        await page.GetByLabel("Rozumím, že deaktivací účtu ztratím přístup k tomuto účtu.").CheckAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Deaktivovat účet" }).ClickAsync();

        await page.WaitForURLAsync(new Regex("/login$"));
        await page.FillAsync("#email", email);
        await page.FillAsync("#password", newPassword);
        await page.GetByRole(AriaRole.Button, new() { Name = "Přihlásit se" }).ClickAsync();
        await Expect(page.Locator("p[role='alert']")).ToContainTextAsync("Nesprávný e-mail nebo heslo.");
    }
}
