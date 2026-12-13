using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Portal.E2E.Tests;

[Collection(E2ECollection.Name)]
public sealed class RecruitmentLifecycleE2ETests(PlaywrightFixture fixture)
{
    [Fact]
    public async Task FullRecruitmentFlow_FromCompanySetupToOfferAcceptanceAndLiveChat()
    {
        var runId = Guid.NewGuid().ToString("N")[..8];
        var companyName = $"E2E Tech {runId} s.r.o.";
        var jobTitle = $"Senior .NET Engineer {runId}";
        var hrEmail = PortalUiHelpers.UniqueEmail("hr");
        var candidateEmail = PortalUiHelpers.UniqueEmail("candidate");

        await using var hrContext = await fixture.CreateContextAsync();
        await using var candidateContext = await fixture.CreateContextAsync();

        var hrPage = await hrContext.NewPageAsync();
        var candidatePage = await candidateContext.NewPageAsync();

        await PortalUiHelpers.RegisterViaUiAsync(hrPage, hrEmail, "Eva", "Nováková", "company");

        await hrPage.GetByRole(AriaRole.Link, new() { Name = "Profil firmy" }).ClickAsync();
        await Expect(hrPage.GetByRole(AriaRole.Heading, new() { Name = "Firemní profily" })).ToBeVisibleAsync();

        await hrPage.FillAsync("#name", companyName);
        await hrPage.FillAsync("#reg-num", Random.Shared.Next(10_000_000, 99_999_999).ToString());
        await hrPage.FillAsync("#country", "CZ");
        await hrPage.FillAsync("#website", "https://technova.example.cz");
        await hrPage.FillAsync("#address", "Karlínské náměstí 1, Praha");
        await hrPage.FillAsync("#description", "Vývoj webových a cloudových aplikací.");
        await hrPage.GetByRole(AriaRole.Button, new() { Name = "Založit firmu" }).ClickAsync();

        await Expect(hrPage.Locator("p[role='status']")).ToContainTextAsync("Firma byla úspěšně založena.");
        await Expect(hrPage.Locator("tbody tr", new() { HasTextString = companyName })).ToBeVisibleAsync();

        await hrPage.Locator("tbody tr", new() { HasTextString = companyName })
            .GetByRole(AriaRole.Link, new() { Name = "Pozice" }).ClickAsync();
        await Expect(hrPage.GetByRole(AriaRole.Heading, new() { Name = "Správa pracovních pozic" })).ToBeVisibleAsync();

        await hrPage.GetByRole(AriaRole.Link, new() { Name = "Vytvořit novou pozici" }).ClickAsync();
        await Expect(hrPage.GetByRole(AriaRole.Heading, new() { Name = "Vytvoření nové pracovní pozice" })).ToBeVisibleAsync();

        await hrPage.FillAsync("#title", jobTitle);
        await hrPage.SelectOptionAsync("#work-mode", "remote");
        await hrPage.SelectOptionAsync("#employment-type", "full_time");
        await hrPage.FillAsync("#location", "Praha");
        await hrPage.FillAsync("#salary-min", "90000");
        await hrPage.FillAsync("#salary-max", "125000");
        await hrPage.FillAsync("#salary-currency", "CZK");
        await hrPage.SelectOptionAsync("#salary-period", "month");
        await hrPage.FillAsync("#deadline", DateOnly.FromDateTime(DateTime.Today.AddDays(30)).ToString("yyyy-MM-dd"));
        await hrPage.FillAsync("#description", "Vývoj backendu v .NET 10 a PostgreSQL.");
        await hrPage.FillAsync("#requirements", "C#, ASP.NET Core, SQL, Docker");
        await hrPage.GetByRole(AriaRole.Button, new() { Name = "Uložit koncept" }).ClickAsync();

        var jobRow = hrPage.Locator("tbody tr", new() { HasTextString = jobTitle });
        await Expect(jobRow).ToBeVisibleAsync();
        await Expect(jobRow).ToContainTextAsync("Koncept");

        await jobRow.GetByRole(AriaRole.Link, new() { Name = "Náborová kola" }).ClickAsync();
        await Expect(hrPage.GetByRole(AriaRole.Heading, new() { Name = "Náborová kola a pohovorové sloty" })).ToBeVisibleAsync();

        await hrPage.FillAsync("#stage-name", "HR Screening");
        await hrPage.SelectOptionAsync("#stage-kind", "screening");
        await hrPage.FillAsync("#stage-desc", "Kontrola životopisu a zkušeností.");
        await hrPage.GetByRole(AriaRole.Button, new() { Name = "Přidat kolo" }).ClickAsync();
        await Expect(hrPage.Locator("p[role='status']")).ToContainTextAsync("Náborové kolo bylo uloženo.");

        await hrPage.FillAsync("#stage-name", "Technický pohovor");
        await hrPage.SelectOptionAsync("#stage-kind", "interview");
        await hrPage.FillAsync("#stage-desc", "Online rozhovor s tech leadem.");
        await hrPage.GetByRole(AriaRole.Button, new() { Name = "Přidat kolo" }).ClickAsync();
        await Expect(hrPage.Locator("tbody tr", new() { HasTextString = "Technický pohovor" })).ToBeVisibleAsync();

        await hrPage.FillAsync("#slot-date", DateOnly.FromDateTime(DateTime.Today.AddDays(2)).ToString("yyyy-MM-dd"));
        await hrPage.FillAsync("#slot-start-time", "10:00");
        await hrPage.DispatchEventAsync("#slot-start-time", "change");
        await hrPage.FillAsync("#slot-end-time", "11:00");
        await hrPage.DispatchEventAsync("#slot-end-time", "change");
        await hrPage.FillAsync("#slot-location", "Praha – zasedačka A");
        await hrPage.FillAsync("#slot-url", "https://meet.example.cz/e2e-pohovor");
        await hrPage.GetByRole(AriaRole.Button, new() { Name = "Vytvořit slot" }).ClickAsync();

        await Expect(hrPage.Locator("p[role='status']")).ToContainTextAsync("Pohovorový slot byl uložen.");
        await Expect(hrPage.Locator("tbody tr", new() { HasTextString = "Volný" })).ToBeVisibleAsync();

        await hrPage.GetByRole(AriaRole.Link, new() { Name = "← Zpět na pozice" }).ClickAsync();
        await Expect(jobRow).ToBeVisibleAsync();
        await jobRow.GetByRole(AriaRole.Button, new() { Name = "Publikovat" }).ClickAsync();
        await Expect(jobRow).ToContainTextAsync("Publikováno");

        await PortalUiHelpers.RegisterViaUiAsync(candidatePage, candidateEmail, "Jan", "Dvořák", "candidate");

        await candidatePage.GetByRole(AriaRole.Link, new() { Name = "Můj profil" }).ClickAsync();
        await Expect(candidatePage.GetByRole(AriaRole.Heading, new() { Name = "Profil uchazeče" })).ToBeVisibleAsync();

        await candidatePage.FillAsync("#phone", "+420777111222");
        await candidatePage.FillAsync("#headline", "Backend .NET Developer");
        await candidatePage.FillAsync("#city", "Praha");
        await candidatePage.FillAsync("#country", "CZ");
        await candidatePage.FillAsync("#skills", "C#, ASP.NET Core, PostgreSQL, Docker");
        await candidatePage.FillAsync("#summary", "5 let zkušeností s vývojem distribuovaných API.");
        await candidatePage.GetByRole(AriaRole.Button, new() { Name = "Uložit profil" }).ClickAsync();
        await Expect(candidatePage.Locator("p[role='status']")).ToContainTextAsync("Profil byl úspěšně uložen.");

        await candidatePage.FillAsync("#exp-employer", "Acme Software s.r.o.");
        await candidatePage.FillAsync("#exp-position", "C# Developer");
        await candidatePage.FillAsync("#exp-start", "2022-01-01");
        await candidatePage.FillAsync("#exp-desc", "Vývoj mikroslužeb.");
        await candidatePage.GetByRole(AriaRole.Button, new() { Name = "Přidat zkušenost" }).ClickAsync();
        await Expect(candidatePage.Locator("p[role='status']")).ToContainTextAsync("Pracovní zkušenost byla uložena.");

        await candidatePage.FillAsync("#edu-school", "ČVUT v Praze");
        await candidatePage.FillAsync("#edu-field", "Softwarové inženýrství");
        await candidatePage.FillAsync("#edu-degree", "Ing.");
        await candidatePage.FillAsync("#edu-start", "2018-09-01");
        await candidatePage.FillAsync("#edu-end", "2023-06-30");
        await candidatePage.GetByRole(AriaRole.Button, new() { Name = "Přidat vzdělání" }).ClickAsync();
        await Expect(candidatePage.Locator("p[role='status']")).ToContainTextAsync("Vzdělání bylo uloženo.");

        await candidatePage.GetByRole(AriaRole.Link, new() { Name = "Životopisy" }).ClickAsync();
        await Expect(candidatePage.GetByRole(AriaRole.Heading, new() { Name = "Životopisy (CV)" })).ToBeVisibleAsync();

        await candidatePage.SetInputFilesAsync("#cv-file", PortalUiHelpers.CreateValidPdfPayload("jan_dvorak_cv.pdf"));
        await candidatePage.GetByRole(AriaRole.Button, new() { Name = "Nahrát životopis" }).ClickAsync();
        await Expect(candidatePage.Locator("p[role='status']")).ToContainTextAsync("Životopis byl úspěšně nahrán.");
        await Expect(candidatePage.Locator("tbody tr", new() { HasTextString = "jan_dvorak_cv.pdf" })).ToContainTextAsync("Aktivní CV");

        await candidatePage.GetByRole(AriaRole.Link, new() { Name = "Nabídky práce" }).ClickAsync();
        await candidatePage.FillAsync("#search-q", runId);
        await candidatePage.Locator("label.mode-option", new() { HasTextString = "Na dálku" }).ClickAsync();
        await candidatePage.GetByRole(AriaRole.Button, new() { Name = "Vyhledat" }).ClickAsync();

        var publicJobCard = candidatePage.Locator("a.job-row", new() { HasTextString = jobTitle });
        await Expect(publicJobCard).ToBeVisibleAsync();
        await publicJobCard.ClickAsync();

        await Expect(candidatePage.GetByRole(AriaRole.Heading, new() { Name = jobTitle })).ToBeVisibleAsync();
        await candidatePage.FillAsync("#cover-message", "Dobrý den, mám velký zájem o tuto .NET pozici.");
        await candidatePage.GetByRole(AriaRole.Button, new() { Name = "Odeslat přihlášku" }).ClickAsync();

        await Expect(candidatePage.Locator("p[role='status']")).ToContainTextAsync("Vaše přihláška byla úspěšně odeslána.");

        await candidatePage.GetByRole(AriaRole.Link, new() { Name = "Zobrazit detail přihlášky" }).ClickAsync();
        await Expect(candidatePage.GetByRole(AriaRole.Heading, new() { Name = jobTitle })).ToBeVisibleAsync();

        var interviewSection = candidatePage.Locator(".interview-section");
        var meetingLink = interviewSection.Locator("a[href='https://meet.example.cz/e2e-pohovor']");
        await Expect(interviewSection).ToContainTextAsync("Online pohovor");
        await Expect(meetingLink).ToHaveCountAsync(0);
        await Expect(interviewSection.GetByRole(AriaRole.Button, new() { Name = "Rezervovat" })).ToBeVisibleAsync();
        await interviewSection.GetByRole(AriaRole.Button, new() { Name = "Rezervovat" }).ClickAsync();
        await Expect(interviewSection.Locator("p[role='status']")).ToContainTextAsync("Termín pohovoru byl úspěšně rezervován.");
        await Expect(interviewSection).ToContainTextAsync("Potvrzeno");
        await Expect(meetingLink).ToBeVisibleAsync();

        await interviewSection.GetByRole(AriaRole.Button, new() { Name = "Zrušit rezervaci" }).ClickAsync();
        await Expect(interviewSection.Locator("p[role='status']")).ToContainTextAsync("Rezervace byla zrušena.");
        await Expect(interviewSection).ToContainTextAsync("Historie zrušených rezervací (1)");
        await Expect(meetingLink).ToHaveCountAsync(0);

        await interviewSection.GetByRole(AriaRole.Button, new() { Name = "Rezervovat" }).ClickAsync();
        await Expect(interviewSection.Locator("p[role='status']")).ToContainTextAsync("Termín pohovoru byl úspěšně rezervován.");

        await jobRow.GetByRole(AriaRole.Link, new() { Name = "Uchazeči" }).ClickAsync();
        var applicantRow = hrPage.Locator("tbody tr", new() { HasTextString = "Jan Dvořák" });
        await Expect(applicantRow).ToBeVisibleAsync();
        await applicantRow.GetByRole(AriaRole.Link, new() { Name = "Detail a nábor" }).ClickAsync();

        await Expect(hrPage.GetByRole(AriaRole.Heading, new() { Name = "Jan Dvořák" })).ToBeVisibleAsync();
        await Expect(hrPage.Locator("body")).ToContainTextAsync("Backend .NET Developer");
        await Expect(hrPage.Locator("body")).ToContainTextAsync("jan_dvorak_cv.pdf");
        await Expect(hrPage.Locator("body")).ToContainTextAsync("ČVUT v Praze");

        await hrPage.SelectOptionAsync("#app-status-select", "in_progress");
        await hrPage.GetByRole(AriaRole.Button, new() { Name = "Uložit stav", Exact = true }).ClickAsync();
        await Expect(hrPage.Locator("p[role='status']")).ToContainTextAsync("Stav přihlášky byl aktualizován.");

        var screeningCard = hrPage.Locator("article.review-item", new() { HasTextString = "HR Screening" });
        await screeningCard.Locator("select[id^='stage-status-']").SelectOptionAsync("passed");
        await screeningCard.GetByRole(AriaRole.Button, new() { Name = "Uložit stav kola" }).ClickAsync();
        await Expect(screeningCard).ToContainTextAsync("Splněno");

        await screeningCard.Locator("input[id^='eval-score-']").FillAsync("92");
        await screeningCard.Locator("textarea[id^='eval-note-']").FillAsync("Silný .NET profil, doporučuji do technického kola.");
        await screeningCard.GetByRole(AriaRole.Button, new() { Name = "Uložit hodnocení" }).ClickAsync();
        await Expect(screeningCard).ToContainTextAsync("92 / 100");
        await Expect(screeningCard).ToContainTextAsync("Silný .NET profil, doporučuji do technického kola.");

        var hrMessage = $"Dobrý den Jane, těšíme se na pohovor ({runId}).";
        var candidateReply = $"Dobrý den Evo, děkuji, termín mám potvrzený ({runId}).";

        await hrPage.Locator("textarea[id^='chat-input-']").FillAsync(hrMessage);
        await hrPage.GetByRole(AriaRole.Button, new() { Name = "Odeslat zprávu" }).ClickAsync();

        await Expect(hrPage.Locator(".chat-history")).ToContainTextAsync(hrMessage);
        await Expect(candidatePage.Locator(".chat-history")).ToContainTextAsync(hrMessage, new() { Timeout = 15_000 });

        await candidatePage.Locator("textarea[id^='chat-input-']").FillAsync(candidateReply);
        await candidatePage.GetByRole(AriaRole.Button, new() { Name = "Odeslat zprávu" }).ClickAsync();

        await Expect(candidatePage.Locator(".chat-history")).ToContainTextAsync(candidateReply);
        await Expect(hrPage.Locator(".chat-history")).ToContainTextAsync(candidateReply, new() { Timeout = 15_000 });

        await hrPage.SelectOptionAsync("#app-status-select", "accepted");
        await hrPage.GetByRole(AriaRole.Button, new() { Name = "Uložit stav", Exact = true }).ClickAsync();
        await Expect(hrPage.Locator("p[role='status']")).ToContainTextAsync("Stav přihlášky byl aktualizován.");

        await hrPage.GetByRole(AriaRole.Link, new() { Name = "Správa pozic" }).ClickAsync();
        await jobRow.GetByRole(AriaRole.Button, new() { Name = "Uzavřít" }).ClickAsync();
        await Expect(jobRow).ToContainTextAsync("Uzavřeno");

        await using var visitorContext = await fixture.CreateContextAsync();
        var visitorPage = await visitorContext.NewPageAsync();
        await PortalUiHelpers.OpenAppAsync(visitorPage, $"/?q={runId}");
        await Expect(visitorPage.Locator("body")).ToContainTextAsync("Žádné odpovídající nabídky");
    }
}
