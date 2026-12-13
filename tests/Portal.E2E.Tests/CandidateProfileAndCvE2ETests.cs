using System.Text;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Portal.E2E.Tests;

[Collection(E2ECollection.Name)]
public sealed class CandidateProfileAndCvE2ETests(PlaywrightFixture fixture)
{
    [Fact]
    public async Task CvHistoryNavigatesBetweenPagesAndUpdatesAiDocumentChoices()
    {
        using var seeder = new PortalApiSeeder(fixture.BaseUrl);
        var email = PortalUiHelpers.UniqueEmail("cv-pages");
        var auth = await seeder.RegisterAsync(email, "Jan", "Nový", "candidate");
        for (var i = 0; i < 21; i++)
            await seeder.UploadPdfCvAsync(auth.AccessToken, $"cv-{i}.pdf", setAsCurrent: i == 0);

        await using var context = await fixture.CreateContextAsync();
        var page = await context.NewPageAsync();
        await PortalUiHelpers.LoginViaUiAsync(page, email);
        await page.GetByRole(AriaRole.Link, new() { Name = "Životopisy" }).ClickAsync();
        var pager = page.GetByRole(AriaRole.Navigation, new() { Name = "Stránkování životopisů" });
        await Expect(page.Locator("tbody tr")).ToHaveCountAsync(20);
        await pager.GetByRole(AriaRole.Button, new() { Name = "Další" }).ClickAsync();
        await Expect(page.Locator("tbody tr")).ToHaveCountAsync(1);
        await Expect(page.Locator("#ai-cv-select")).ToContainTextAsync("cv-0.pdf");
        await Expect(pager.GetByRole(AriaRole.Button, new() { Name = "Další" })).ToBeDisabledAsync();
        await pager.GetByRole(AriaRole.Button, new() { Name = "Předchozí" }).ClickAsync();
        await Expect(page.Locator("tbody tr")).ToHaveCountAsync(20);
    }

    [Fact]
    public async Task CandidateProfile_CanEditAndDeleteExperienceAndEducation_AndValidatesDates()
    {
        var email = PortalUiHelpers.UniqueEmail("prof-crud");
        await using var context = await fixture.CreateContextAsync();
        var page = await context.NewPageAsync();

        await PortalUiHelpers.RegisterViaUiAsync(page, email, "Ondřej", "Procházka", "candidate");
        await page.GetByRole(AriaRole.Link, new() { Name = "Můj profil" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Profil uchazeče" })).ToBeVisibleAsync();

        var expSection = page.Locator("section", new()
        {
            Has = page.GetByRole(AriaRole.Heading, new() { Name = "Pracovní zkušenosti", Exact = true })
        });
        var eduSection = page.Locator("section", new()
        {
            Has = page.GetByRole(AriaRole.Heading, new() { Name = "Vzdělání", Exact = true })
        });

        await expSection.Locator("#exp-employer").FillAsync("Bad Dates s.r.o.");
        await expSection.Locator("#exp-position").FillAsync("Junior Dev");
        await expSection.Locator("#exp-start").FillAsync("2024-05-01");
        await expSection.Locator("#exp-end").FillAsync("2023-01-01");
        await expSection.GetByRole(AriaRole.Button, new() { Name = "Přidat zkušenost" }).ClickAsync();
        await Expect(expSection.Locator(".validation-errors")).ToBeVisibleAsync();

        await expSection.Locator("#exp-end").FillAsync("2025-02-01");
        await expSection.Locator("#exp-desc").FillAsync("Původní popis praxe.");
        await expSection.GetByRole(AriaRole.Button, new() { Name = "Přidat zkušenost" }).ClickAsync();
        await Expect(page.Locator("p[role='status']")).ToContainTextAsync("Pracovní zkušenost byla uložena.");

        var expArticle = expSection.Locator("article", new() { HasTextString = "Bad Dates s.r.o." });
        await Expect(expArticle).ToBeVisibleAsync();

        await expArticle.GetByRole(AriaRole.Button, new() { Name = "Upravit", Exact = true }).ClickAsync();
        await Expect(expSection.GetByRole(AriaRole.Button, new() { Name = "Uložit změny" })).ToBeVisibleAsync();
        await expSection.GetByRole(AriaRole.Button, new() { Name = "Zrušit", Exact = true }).ClickAsync();
        await Expect(expSection.GetByRole(AriaRole.Button, new() { Name = "Přidat zkušenost" })).ToBeVisibleAsync();

        await expArticle.GetByRole(AriaRole.Button, new() { Name = "Upravit", Exact = true }).ClickAsync();
        await expSection.Locator("#exp-employer").FillAsync("Good Tech a.s.");
        await expSection.Locator("#exp-position").FillAsync("Senior .NET Engineer");
        await expSection.GetByRole(AriaRole.Button, new() { Name = "Uložit změny" }).ClickAsync();

        var updatedExpArticle = expSection.Locator("article", new() { HasTextString = "Good Tech a.s." });
        await Expect(updatedExpArticle).ToContainTextAsync("Senior .NET Engineer");

        await updatedExpArticle.GetByRole(AriaRole.Button, new() { Name = "Smazat", Exact = true }).ClickAsync();
        await Expect(page.Locator("p[role='status']")).ToContainTextAsync("Pracovní zkušenost byla odstraněna.");
        await Expect(expSection).ToContainTextAsync("Zatím nemáte přidané žádné pracovní zkušenosti.");

        await eduSection.Locator("#edu-school").FillAsync("MFF UK");
        await eduSection.Locator("#edu-field").FillAsync("Informatika");
        await eduSection.Locator("#edu-degree").FillAsync("Bc.");
        await eduSection.Locator("#edu-start").FillAsync("2019-09-01");
        await eduSection.Locator("#edu-end").FillAsync("2022-06-30");
        await eduSection.GetByRole(AriaRole.Button, new() { Name = "Přidat vzdělání" }).ClickAsync();
        await Expect(page.Locator("p[role='status']")).ToContainTextAsync("Vzdělání bylo uloženo.");

        var eduArticle = eduSection.Locator("article", new() { HasTextString = "MFF UK" });
        await eduArticle.GetByRole(AriaRole.Button, new() { Name = "Upravit", Exact = true }).ClickAsync();
        await eduSection.Locator("#edu-degree").FillAsync("Mgr.");
        await eduSection.Locator("#edu-end").FillAsync("2024-06-30");
        await eduSection.GetByRole(AriaRole.Button, new() { Name = "Uložit změny" }).ClickAsync();
        await Expect(eduArticle).ToContainTextAsync("Mgr.");

        await eduArticle.GetByRole(AriaRole.Button, new() { Name = "Smazat", Exact = true }).ClickAsync();
        await Expect(page.Locator("p[role='status']")).ToContainTextAsync("Vzdělání bylo odstraněno.");
        await Expect(eduSection).ToContainTextAsync("Zatím nemáte přidané žádné vzdělání.");
    }

    [Fact]
    public async Task CandidateCv_SupportsPdfAndDocx_SwitchingActive_Downloading_AndRejectsInvalidFiles()
    {
        var email = PortalUiHelpers.UniqueEmail("cv-mgr");
        await using var context = await fixture.CreateContextAsync();
        var page = await context.NewPageAsync();

        await PortalUiHelpers.RegisterViaUiAsync(page, email, "Klára", "Dvořáková", "candidate");
        await page.GetByRole(AriaRole.Link, new() { Name = "Životopisy" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Životopisy (CV)" })).ToBeVisibleAsync();

        await page.SetInputFilesAsync("#cv-file", new FilePayload
        {
            Name = "malware.exe",
            MimeType = "application/octet-stream",
            Buffer = [0x4D, 0x5A, 0x90, 0x00]
        });
        await page.GetByRole(AriaRole.Button, new() { Name = "Nahrát životopis" }).ClickAsync();
        await Expect(page.Locator("p[role='alert']")).ToContainTextAsync("Nepodporovaný formát souboru.");

        await page.SetInputFilesAsync("#cv-file", new FilePayload
        {
            Name = "fake.pdf",
            MimeType = "application/pdf",
            Buffer = Encoding.UTF8.GetBytes("Toto neni platna hlavicka PDF souboru")
        });
        await page.GetByRole(AriaRole.Button, new() { Name = "Nahrát životopis" }).ClickAsync();
        await Expect(page.Locator("p[role='alert']")).ToContainTextAsync("Obsah souboru neodpovídá platnému formátu");

        await page.SetInputFilesAsync("#cv-file", new FilePayload
        {
            Name = "empty.pdf",
            MimeType = "application/pdf",
            Buffer = []
        });
        await page.GetByRole(AriaRole.Button, new() { Name = "Nahrát životopis" }).ClickAsync();
        await Expect(page.Locator("p[role='alert']")).ToContainTextAsync("Nahraný soubor nesmí být prázdný.");

        await page.SetInputFilesAsync("#cv-file", PortalUiHelpers.CreateValidPdfPayload("klara_v1.pdf"));
        await page.GetByRole(AriaRole.Button, new() { Name = "Nahrát životopis" }).ClickAsync();
        await Expect(page.Locator("p[role='status']")).ToContainTextAsync("Životopis byl úspěšně nahrán.");

        var pdfRow = page.Locator("tbody tr", new() { HasTextString = "klara_v1.pdf" });
        await Expect(pdfRow).ToContainTextAsync("Aktivní CV");

        await page.GetByLabel("Nastavit ihned jako aktuální (hlavní) životopis").UncheckAsync();
        await page.SetInputFilesAsync("#cv-file", PortalApiSeeder.CreateValidDocxPayload("klara_v2.docx"));
        await page.GetByRole(AriaRole.Button, new() { Name = "Nahrát životopis" }).ClickAsync();
        await Expect(page.Locator("p[role='status']")).ToContainTextAsync("Životopis byl úspěšně nahrán.");

        var docxRow = page.Locator("tbody tr", new() { HasTextString = "klara_v2.docx" });
        await Expect(docxRow).ToContainTextAsync("Archivní verze");

        await docxRow.GetByRole(AriaRole.Button, new() { Name = "Nastavit jako aktivní" }).ClickAsync();
        await Expect(page.Locator("p[role='status']")).ToContainTextAsync("Aktivní životopis byl změněn.");
        await Expect(docxRow).ToContainTextAsync("Aktivní CV");
        await Expect(pdfRow).ToContainTextAsync("Archivní verze");

        var download = await page.RunAndWaitForDownloadAsync(async () =>
        {
            await pdfRow.GetByRole(AriaRole.Button, new() { Name = "Stáhnout" }).ClickAsync();
        });
        Assert.Equal("klara_v1.pdf", download.SuggestedFilename);
    }

    [Fact]
    public async Task ProfileSnapshotInSubmittedApplication_StaysImmutableAfterLaterProfileEdit()
    {
        var runId = Guid.NewGuid().ToString("N")[..8];
        using var seeder = new PortalApiSeeder(fixture.BaseUrl);
        var hr = await seeder.RegisterAsync(PortalUiHelpers.UniqueEmail("snap-hr"), "Eva", "HR", "company");
        var company = await seeder.CreateCompanyAsync(hr.AccessToken, $"Snap {runId} s.r.o.");
        var job = await seeder.CreateJobAsync(hr.AccessToken, company.Company.Id, $"Snapshot Dev {runId}", publish: true);

        try
        {
            await using var context = await fixture.CreateContextAsync();
            var page = await context.NewPageAsync();
            await PortalUiHelpers.RegisterViaUiAsync(page, PortalUiHelpers.UniqueEmail("snap-cand"), "Filip", "Původní", "candidate");

            await page.GetByRole(AriaRole.Link, new() { Name = "Můj profil" }).ClickAsync();
            await page.FillAsync("#headline", "Původní .NET Headline");
            await page.FillAsync("#skills", "C#, SQL");
            await page.GetByRole(AriaRole.Button, new() { Name = "Uložit profil" }).ClickAsync();
            await Expect(page.Locator("p[role='status']")).ToContainTextAsync("Profil byl úspěšně uložen.");

            await page.GetByRole(AriaRole.Link, new() { Name = "Životopisy" }).ClickAsync();
            await page.SetInputFilesAsync("#cv-file", PortalUiHelpers.CreateValidPdfPayload("filip_cv.pdf"));
            await page.GetByRole(AriaRole.Button, new() { Name = "Nahrát životopis" }).ClickAsync();
            await Expect(page.Locator("p[role='status']")).ToContainTextAsync("Životopis byl úspěšně nahrán.");

            await page.GetByRole(AriaRole.Link, new() { Name = "Nabídky práce" }).ClickAsync();
            await page.FillAsync("#search-q", runId);
            await page.GetByRole(AriaRole.Button, new() { Name = "Vyhledat" }).ClickAsync();
            await page.Locator("a.job-row", new() { HasTextString = $"Snapshot Dev {runId}" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Odeslat přihlášku" }).ClickAsync();
            await Expect(page.Locator("p[role='status']")).ToContainTextAsync("Vaše přihláška byla úspěšně odeslána.");

            await page.GetByRole(AriaRole.Link, new() { Name = "Můj profil" }).ClickAsync();
            await page.FillAsync("#last-name", "Změněný");
            await page.FillAsync("#headline", "Úplně jiná pozice v Rustu");
            await page.FillAsync("#skills", "Rust, Go");
            await page.GetByRole(AriaRole.Button, new() { Name = "Uložit profil" }).ClickAsync();
            await Expect(page.Locator("p[role='status']")).ToContainTextAsync("Profil byl úspěšně uložen.");

            await page.GetByRole(AriaRole.Link, new() { Name = "Moje přihlášky" }).ClickAsync();
            await page.Locator("tbody tr", new() { HasTextString = $"Snapshot Dev {runId}" })
                .GetByRole(AriaRole.Link, new() { Name = "Detail" }).ClickAsync();

            var snapshotCard = page.Locator("article", new()
            {
                Has = page.GetByRole(AriaRole.Heading, new() { Name = "Odeslaný snímek profilu" })
            });
            await Expect(snapshotCard).ToContainTextAsync("Filip Původní");
            await Expect(snapshotCard).ToContainTextAsync("Původní .NET Headline");
            await Expect(snapshotCard).Not.ToContainTextAsync("Úplně jiná pozice v Rustu");
        }
        finally
        {
            await seeder.CloseJobsSafelyAsync(hr.AccessToken, company.Company.Id, [job.Id]);
        }
    }
}
