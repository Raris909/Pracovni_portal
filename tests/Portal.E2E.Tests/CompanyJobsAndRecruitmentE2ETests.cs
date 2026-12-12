using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Portal.E2E.Tests;

[Collection(E2ECollection.Name)]
public sealed class CompanyJobsAndRecruitmentE2ETests(PlaywrightFixture fixture)
{
    [Fact]
    public async Task CompanyJobs_EditDraft_ValidateSalary_RejectExpiredPublish_AndSwitchCompanies()
    {
        var runId = Guid.NewGuid().ToString("N")[..8];
        var ico = Random.Shared.Next(10_000_000, 99_999_999).ToString();
        var hrEmail = PortalUiHelpers.UniqueEmail("job-mgmt");

        using var seeder = new PortalApiSeeder(fixture.BaseUrl);
        var hr = await seeder.RegisterAsync(hrEmail, "Hana", "Manazerova", "company");
        var companyA = await seeder.CreateCompanyAsync(hr.AccessToken, $"Alpha {runId} s.r.o.", ico);
        var companyB = await seeder.CreateCompanyAsync(hr.AccessToken, $"Beta {runId} s.r.o.");
        await seeder.CreateJobAsync(hr.AccessToken, companyB.Company.Id, $"Beta Pozice {runId}", publish: false);

        await using var context = await fixture.CreateContextAsync();
        var page = await context.NewPageAsync();
        await PortalUiHelpers.LoginViaUiAsync(page, hrEmail);
        await page.WaitForURLAsync("**/account");

        await page.GetByRole(AriaRole.Link, new() { Name = "Profil firmy" }).ClickAsync();
        await page.FillAsync("#name", $"Duplicitni {runId}");
        await page.FillAsync("#reg-num", ico);
        await page.FillAsync("#country", "CZ");
        await page.GetByRole(AriaRole.Button, new() { Name = "Založit firmu" }).ClickAsync();
        await Expect(page.Locator("p[role='alert']")).ToContainTextAsync("Firma s tímto registračním číslem již v dané zemi existuje.");

        await page.GetByRole(AriaRole.Link, new() { Name = "Správa pozic" }).ClickAsync();
        await Expect(page.Locator("#company-select")).ToBeVisibleAsync();

        await page.SelectOptionAsync("#company-select", companyB.Company.Id.ToString());
        await Expect(page.Locator("tbody tr", new() { HasTextString = $"Beta Pozice {runId}" })).ToBeVisibleAsync();

        await page.SelectOptionAsync("#company-select", companyA.Company.Id.ToString());
        await page.GetByRole(AriaRole.Link, new() { Name = "Vytvořit novou pozici" }).ClickAsync();

        await page.FillAsync("#title", $"Koncept {runId}");
        await page.SelectOptionAsync("#work-mode", "hybrid");
        await page.SelectOptionAsync("#employment-type", "full_time");
        await page.FillAsync("#salary-min", "120000");
        await page.FillAsync("#salary-max", "80000");
        await page.FillAsync("#salary-currency", "CZK");
        await page.SelectOptionAsync("#salary-period", "month");
        await page.FillAsync("#description", "Popis pozice.");
        await page.GetByRole(AriaRole.Button, new() { Name = "Uložit koncept" }).ClickAsync();
        await Expect(page.Locator(".validation-errors")).ToBeVisibleAsync();

        await page.FillAsync("#salary-min", "80000");
        await page.FillAsync("#salary-max", "110000");
        await page.FillAsync("#deadline", DateOnly.FromDateTime(DateTime.Today.AddDays(-2)).ToString("yyyy-MM-dd"));
        await page.GetByRole(AriaRole.Button, new() { Name = "Uložit koncept" }).ClickAsync();

        var jobRow = page.Locator("tbody tr", new() { HasTextString = $"Koncept {runId}" });
        await Expect(jobRow).ToBeVisibleAsync();
        await jobRow.GetByRole(AriaRole.Button, new() { Name = "Publikovat" }).ClickAsync();
        await Expect(page.Locator("p[role='alert']")).ToContainTextAsync("Nabídku nelze publikovat");

        await jobRow.GetByRole(AriaRole.Link, new() { Name = "Upravit" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Úprava pracovní pozice" })).ToBeVisibleAsync();

        await page.FillAsync("#title", $"Upravený koncept {runId}");
        await page.FillAsync("#deadline", DateOnly.FromDateTime(DateTime.Today.AddDays(20)).ToString("yyyy-MM-dd"));
        await page.GetByRole(AriaRole.Button, new() { Name = "Uložit koncept" }).ClickAsync();

        var updatedRow = page.Locator("tbody tr", new() { HasTextString = $"Upravený koncept {runId}" });
        await Expect(updatedRow).ToBeVisibleAsync();
        await Expect(updatedRow).ToContainTextAsync("Koncept");
    }

    [Fact]
    public async Task JobRecruitment_CanReorderEditDeleteStages_AndManageSlotConflictsAndDeactivation()
    {
        var runId = Guid.NewGuid().ToString("N")[..8];
        var hrEmail = PortalUiHelpers.UniqueEmail("rec-mgmt");

        using var seeder = new PortalApiSeeder(fixture.BaseUrl);
        var hr = await seeder.RegisterAsync(hrEmail, "Pavel", "Naborar", "company");
        var company = await seeder.CreateCompanyAsync(hr.AccessToken, $"Recruit {runId} s.r.o.");
        var job = await seeder.CreateJobAsync(hr.AccessToken, company.Company.Id, $"Kola Pozice {runId}", publish: false);

        await using var context = await fixture.CreateContextAsync();
        var page = await context.NewPageAsync();
        await PortalUiHelpers.LoginViaUiAsync(page, hrEmail);
        await page.WaitForURLAsync("**/account");

        await page.GetByRole(AriaRole.Link, new() { Name = "Správa pozic" }).ClickAsync();
        await page.Locator("tbody tr", new() { HasTextString = $"Kola Pozice {runId}" })
            .GetByRole(AriaRole.Link, new() { Name = "Náborová kola" }).ClickAsync();

        var stagesSection = page.Locator("section", new()
        {
            Has = page.GetByRole(AriaRole.Heading, new() { Name = "1. Náborová kola pozice" })
        });
        var slotsSection = page.Locator("section", new()
        {
            Has = page.GetByRole(AriaRole.Heading, new() { Name = "2. Pohovorové sloty (termíny)" })
        });

        await stagesSection.Locator("#stage-name").FillAsync("Screening");
        await stagesSection.Locator("#stage-kind").SelectOptionAsync("screening");
        await stagesSection.GetByRole(AriaRole.Button, new() { Name = "Přidat kolo" }).ClickAsync();
        await Expect(stagesSection.Locator("tbody tr")).ToHaveCountAsync(1);

        await stagesSection.Locator("#stage-name").FillAsync("Pohovor");
        await stagesSection.Locator("#stage-kind").SelectOptionAsync("interview");
        await stagesSection.GetByRole(AriaRole.Button, new() { Name = "Přidat kolo" }).ClickAsync();
        await Expect(stagesSection.Locator("tbody tr")).ToHaveCountAsync(2);

        await stagesSection.Locator("#stage-name").FillAsync("Domácí úkol");
        await stagesSection.Locator("#stage-kind").SelectOptionAsync("test");
        await stagesSection.GetByRole(AriaRole.Button, new() { Name = "Přidat kolo" }).ClickAsync();
        await Expect(stagesSection.Locator("tbody tr")).ToHaveCountAsync(3);

        await stagesSection.Locator("tbody tr", new() { HasTextString = "Domácí úkol" })
            .Locator("button[title='Posunout nahoru']").ClickAsync();
        await Expect(page.Locator("p[role='status']")).ToContainTextAsync("Pořadí náborových kol bylo aktualizováno.");
        await Expect(stagesSection.Locator("tbody tr").Nth(1)).ToContainTextAsync("Domácí úkol");
        await Expect(stagesSection.Locator("tbody tr").Nth(2)).ToContainTextAsync("Pohovor");

        await stagesSection.Locator("tbody tr", new() { HasTextString = "Domácí úkol" })
            .GetByRole(AriaRole.Button, new() { Name = "Upravit", Exact = true }).ClickAsync();
        await stagesSection.Locator("#stage-name").FillAsync("Kódovací úkol");
        await stagesSection.GetByRole(AriaRole.Button, new() { Name = "Uložit změny kola" }).ClickAsync();
        await Expect(stagesSection.Locator("tbody tr", new() { HasTextString = "Kódovací úkol" })).ToBeVisibleAsync();

        await stagesSection.Locator("tbody tr", new() { HasTextString = "Kódovací úkol" })
            .GetByRole(AriaRole.Button, new() { Name = "Smazat", Exact = true }).ClickAsync();
        await Expect(page.Locator("p[role='status']")).ToContainTextAsync("Náborové kolo bylo odstraněno.");
        await Expect(stagesSection.Locator("tbody tr")).ToHaveCountAsync(2);

        var slotDate = DateOnly.FromDateTime(DateTime.Today.AddDays(5)).ToString("yyyy-MM-dd");

        await slotsSection.Locator("#slot-date").FillAsync(slotDate);
        await slotsSection.Locator("#slot-start-time").FillAsync("14:00");
        await slotsSection.Locator("#slot-start-time").DispatchEventAsync("change");
        await slotsSection.Locator("#slot-end-time").FillAsync("13:00");
        await slotsSection.Locator("#slot-end-time").DispatchEventAsync("change");
        await slotsSection.GetByRole(AriaRole.Button, new() { Name = "Vytvořit slot" }).ClickAsync();
        await Expect(page.Locator("p[role='alert']")).ToContainTextAsync("Čas konce pohovoru musí být později než čas začátku.");

        await slotsSection.Locator("#slot-start-time").FillAsync("10:00");
        await slotsSection.Locator("#slot-start-time").DispatchEventAsync("change");
        await slotsSection.Locator("#slot-end-time").FillAsync("11:00");
        await slotsSection.Locator("#slot-end-time").DispatchEventAsync("change");
        await slotsSection.Locator("#slot-location").FillAsync("Kancelář Brno");
        await slotsSection.GetByRole(AriaRole.Button, new() { Name = "Vytvořit slot" }).ClickAsync();
        await Expect(page.Locator("p[role='status']")).ToContainTextAsync("Pohovorový slot byl uložen.");
        await Expect(slotsSection.Locator("tbody tr", new() { HasTextString = "Kancelář Brno" })).ToContainTextAsync("Volný");

        await slotsSection.Locator("#slot-date").FillAsync(slotDate);
        await slotsSection.Locator("#slot-start-time").FillAsync("10:30");
        await slotsSection.Locator("#slot-start-time").DispatchEventAsync("change");
        await slotsSection.Locator("#slot-end-time").FillAsync("11:30");
        await slotsSection.Locator("#slot-end-time").DispatchEventAsync("change");
        await slotsSection.GetByRole(AriaRole.Button, new() { Name = "Vytvořit slot" }).ClickAsync();
        await Expect(page.Locator("p[role='alert']")).ToContainTextAsync("HR má v tomto čase jiný aktivní termín.");

        var slotRow = slotsSection.Locator("tbody tr", new() { HasTextString = "Kancelář Brno" });
        await slotRow.GetByRole(AriaRole.Button, new() { Name = "Upravit", Exact = true }).ClickAsync();
        await slotsSection.Locator("#slot-location").FillAsync("Zasedačka 3B");
        await slotsSection.GetByRole(AriaRole.Button, new() { Name = "Uložit změny slotu" }).ClickAsync();
        await Expect(slotsSection.Locator("tbody tr", new() { HasTextString = "Zasedačka 3B" })).ToBeVisibleAsync();

        await slotsSection.Locator("tbody tr", new() { HasTextString = "Zasedačka 3B" })
            .GetByRole(AriaRole.Button, new() { Name = "Deaktivovat" }).ClickAsync();
        await Expect(page.Locator("p[role='status']")).ToContainTextAsync("Pohovorový slot byl deaktivován.");
        await Expect(slotsSection.Locator("tbody tr", new() { HasTextString = "Zasedačka 3B" })).ToContainTextAsync("Neaktivní");
    }

    [Fact]
    public async Task HrCollaboration_AssignFilterDownloadCv_AndShareEvaluationsWithAuthorProtection()
    {
        var runId = Guid.NewGuid().ToString("N")[..8];
        var ownerEmail = PortalUiHelpers.UniqueEmail("collab-owner");
        var recruiterEmail = PortalUiHelpers.UniqueEmail("collab-rec");
        var candidateEmail = PortalUiHelpers.UniqueEmail("collab-cand");

        using var seeder = new PortalApiSeeder(fixture.BaseUrl);
        var owner = await seeder.RegisterAsync(ownerEmail, "Lenka", "Vlastnikova", "company");
        var recruiter = await seeder.RegisterAsync(recruiterEmail, "Jakub", "Naborar", "company");
        var company = await seeder.CreateCompanyAsync(owner.AccessToken, $"Collab {runId} s.r.o.");
        var recruiterMember = await seeder.AddCompanyMemberAsync(owner.AccessToken, company.Company.Id, recruiterEmail, "recruiter");

        var job = await seeder.CreateJobAsync(owner.AccessToken, company.Company.Id, $"Collab Dev {runId}", publish: true);
        await seeder.CreateStageAsync(owner.AccessToken, company.Company.Id, job.Id, "HR Screening", "screening", 1);

        var candidate = await seeder.RegisterAsync(candidateEmail, "Marek", "Uchazec", "candidate");
        var cv = await seeder.UploadPdfCvAsync(candidate.AccessToken, "marek_cv.pdf");
        await seeder.SubmitApplicationAsync(candidate.AccessToken, job.Id, "Přihláška pro HR tým.", [cv.Id]);

        try
        {
            await using var ownerContext = await fixture.CreateContextAsync();
            await using var recruiterContext = await fixture.CreateContextAsync();
            var ownerPage = await ownerContext.NewPageAsync();
            var recruiterPage = await recruiterContext.NewPageAsync();

            await PortalUiHelpers.LoginViaUiAsync(ownerPage, ownerEmail);
            await ownerPage.WaitForURLAsync("**/account");

            await ownerPage.GetByRole(AriaRole.Link, new() { Name = "Správa pozic" }).ClickAsync();
            await ownerPage.Locator("tbody tr", new() { HasTextString = $"Collab Dev {runId}" })
                .GetByRole(AriaRole.Link, new() { Name = "Uchazeči" }).ClickAsync();
            await ownerPage.Locator("tbody tr", new() { HasTextString = "Marek Uchazec" })
                .GetByRole(AriaRole.Link, new() { Name = "Detail a nábor" }).ClickAsync();

            await ownerPage.SelectOptionAsync("#app-assignee-select", recruiterMember.Id.ToString());
            await ownerPage.GetByRole(AriaRole.Button, new() { Name = "Přiřadit", Exact = true }).ClickAsync();
            await Expect(ownerPage.Locator("p[role='status']")).ToContainTextAsync("Odpovědný HR pracovník byl aktualizován.");

            var docsSection = ownerPage.Locator("section", new()
            {
                Has = ownerPage.GetByRole(AriaRole.Heading, new() { Name = "Přiložené dokumenty" })
            });
            var download = await ownerPage.RunAndWaitForDownloadAsync(async () =>
            {
                await docsSection.GetByRole(AriaRole.Button, new() { Name = "Stáhnout" }).ClickAsync();
            });
            Assert.Equal("marek_cv.pdf", download.SuggestedFilename);

            var stageCard = ownerPage.Locator("article.review-item", new() { HasTextString = "HR Screening" });
            await stageCard.Locator("input[id^='eval-score-']").FillAsync("80");
            await stageCard.Locator("textarea[id^='eval-note-']").FillAsync("Původní poznámka vlastníka.");
            await stageCard.GetByRole(AriaRole.Button, new() { Name = "Uložit hodnocení" }).ClickAsync();
            await Expect(stageCard).ToContainTextAsync("80 / 100");

            await stageCard.GetByRole(AriaRole.Button, new() { Name = "Upravit moje hodnocení" }).ClickAsync();
            await stageCard.Locator("input[id^='eval-score-']").FillAsync("85");
            await stageCard.Locator("textarea[id^='eval-note-']").FillAsync("Upravená poznámka vlastníka.");
            await stageCard.GetByRole(AriaRole.Button, new() { Name = "Uložit úpravu hodnocení" }).ClickAsync();
            await Expect(stageCard).ToContainTextAsync("85 / 100");
            await Expect(stageCard).ToContainTextAsync("Upravená poznámka vlastníka.");

            await ownerPage.GetByRole(AriaRole.Link, new() { Name = "← Zpět na uchazeče pozice" }).ClickAsync();
            await ownerPage.SelectOptionAsync("#filter-member", recruiterMember.Id.ToString());
            await ownerPage.SelectOptionAsync("#filter-status", "submitted");
            await Expect(ownerPage.Locator("tbody tr", new() { HasTextString = "Marek Uchazec" })).ToBeVisibleAsync();

            await ownerPage.SelectOptionAsync("#filter-status", "accepted");
            await Expect(ownerPage.Locator("body")).ToContainTextAsync("Zadaným filtrům neodpovídají žádné přihlášky.");

            await PortalUiHelpers.LoginViaUiAsync(recruiterPage, recruiterEmail);
            await recruiterPage.WaitForURLAsync("**/account");

            await recruiterPage.GetByRole(AriaRole.Link, new() { Name = "Správa pozic" }).ClickAsync();
            await recruiterPage.Locator("tbody tr", new() { HasTextString = $"Collab Dev {runId}" })
                .GetByRole(AriaRole.Link, new() { Name = "Uchazeči" }).ClickAsync();
            await recruiterPage.Locator("tbody tr", new() { HasTextString = "Marek Uchazec" })
                .GetByRole(AriaRole.Link, new() { Name = "Detail a nábor" }).ClickAsync();

            var recStageCard = recruiterPage.Locator("article.review-item", new() { HasTextString = "HR Screening" });
            var ownerNoteCard = recStageCard.Locator(".review-note", new() { HasTextString = "Upravená poznámka vlastníka." });
            await Expect(ownerNoteCard).ToBeVisibleAsync();
            await Expect(ownerNoteCard.GetByRole(AriaRole.Button, new() { Name = "Upravit moje hodnocení" })).ToHaveCountAsync(0);

            await recStageCard.Locator("input[id^='eval-score-']").FillAsync("95");
            await recStageCard.Locator("textarea[id^='eval-note-']").FillAsync("Super technický dojem od náboráře.");
            await recStageCard.GetByRole(AriaRole.Button, new() { Name = "Uložit hodnocení" }).ClickAsync();

            var recNoteCard = recStageCard.Locator(".review-note", new() { HasTextString = "Super technický dojem od náboráře." });
            await Expect(recNoteCard).ToContainTextAsync("95 / 100");
            await Expect(recNoteCard.GetByRole(AriaRole.Button, new() { Name = "Upravit moje hodnocení" })).ToBeVisibleAsync();
        }
        finally
        {
            await seeder.CloseJobsSafelyAsync(owner.AccessToken, company.Company.Id, [job.Id]);
        }
    }
}
