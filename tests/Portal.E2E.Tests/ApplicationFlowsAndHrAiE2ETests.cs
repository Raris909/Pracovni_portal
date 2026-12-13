using System.Text.Json;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;
using System.Text.RegularExpressions;

namespace Portal.E2E.Tests;

[Collection(E2ECollection.Name)]
public sealed class ApplicationFlowsAndHrAiE2ETests(PlaywrightFixture fixture)
{
    [Fact]
    public async Task Candidate_SelectsSpecificCv_PreventsDuplicateApplication_AndFiltersMyApplications()
    {
        var runId = Guid.NewGuid().ToString("N")[..8];
        var candidateEmail = PortalUiHelpers.UniqueEmail("app-flow");

        using var seeder = new PortalApiSeeder(fixture.BaseUrl);
        var hr = await seeder.RegisterAsync(PortalUiHelpers.UniqueEmail("app-hr"), "Petra", "HR", "company");
        var company = await seeder.CreateCompanyAsync(hr.AccessToken, $"Apply {runId} s.r.o.");
        var job = await seeder.CreateJobAsync(hr.AccessToken, company.Company.Id, $"Backend {runId}", publish: true);

        var candidate = await seeder.RegisterAsync(candidateEmail, "Lukáš", "Zajemce", "candidate");
        await seeder.UploadPdfCvAsync(candidate.AccessToken, "hlavni_cv.pdf", setAsCurrent: true);
        await seeder.UploadPdfCvAsync(candidate.AccessToken, "specializovane_cv.pdf", setAsCurrent: false);

        try
        {
            await using var context = await fixture.CreateContextAsync();
            var page = await context.NewPageAsync();
            await PortalUiHelpers.LoginViaUiAsync(page, candidateEmail);
            await page.WaitForURLAsync("**/account");

            await page.GetByRole(AriaRole.Link, new() { Name = "Nabídky práce" }).ClickAsync();
            await page.FillAsync("#search-q", runId);
            await page.GetByRole(AriaRole.Button, new() { Name = "Vyhledat" }).ClickAsync();
            await page.Locator("a.job-row", new() { HasTextString = $"Backend {runId}" }).ClickAsync();

            var mainCvCheckbox = page.Locator("label.checkbox-item", new() { HasTextString = "hlavni_cv.pdf" }).Locator("input");
            var specializedCvCheckbox = page.Locator("label.checkbox-item", new() { HasTextString = "specializovane_cv.pdf" }).Locator("input");

            await Expect(mainCvCheckbox).ToBeCheckedAsync();
            await mainCvCheckbox.UncheckAsync();
            await specializedCvCheckbox.CheckAsync();

            await page.FillAsync("#cover-message", "Přikládám specializované CV pro backend.");
            await page.GetByRole(AriaRole.Button, new() { Name = "Odeslat přihlášku" }).ClickAsync();
            await Expect(page.Locator("p[role='status']")).ToContainTextAsync("Vaše přihláška byla úspěšně odeslána.");

            await page.GetByRole(AriaRole.Link, new() { Name = "Zobrazit detail přihlášky" }).ClickAsync();
            var docsCard = page.Locator("article", new()
            {
                Has = page.GetByRole(AriaRole.Heading, new() { Name = "Přiložené dokumenty" })
            });
            await Expect(docsCard).ToContainTextAsync("specializovane_cv.pdf");
            await Expect(docsCard).Not.ToContainTextAsync("hlavni_cv.pdf");

            await page.GetByRole(AriaRole.Link, new() { Name = "Zobrazit pracovní nabídku" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Odeslat přihlášku" }).ClickAsync();
            await Expect(page.Locator("p[role='alert']")).ToContainTextAsync("Na tuto pracovní pozici jste již přihlášku odeslal/a.");

            await page.GetByRole(AriaRole.Link, new() { Name = "Moje přihlášky" }).ClickAsync();
            await Expect(page.Locator("tbody tr", new() { HasTextString = $"Backend {runId}" })).ToBeVisibleAsync();

            await page.SelectOptionAsync("#status-filter", "submitted");
            await Expect(page.Locator("tbody tr", new() { HasTextString = $"Backend {runId}" })).ToBeVisibleAsync();

            await page.SelectOptionAsync("#status-filter", "rejected");
            await Expect(page.Locator("body")).ToContainTextAsync("V tomto stavu nemáte žádné přihlášky.");
        }
        finally
        {
            await seeder.CloseJobsSafelyAsync(hr.AccessToken, company.Company.Id, [job.Id]);
        }
    }

    [Fact]
    public async Task HrApplicationDetail_RunsAiMatchAnalysis_ShowsStructuredResult_AndHandlesFailureAndHistory()
    {
        var runId = Guid.NewGuid().ToString("N")[..8];
        var hrEmail = PortalUiHelpers.UniqueEmail("hr-ai");
        var candidateEmail = PortalUiHelpers.UniqueEmail("cand-ai");

        using var seeder = new PortalApiSeeder(fixture.BaseUrl);
        var hr = await seeder.RegisterAsync(hrEmail, "Zuzana", "Analyticka", "company");
        var company = await seeder.CreateCompanyAsync(hr.AccessToken, $"AI Match {runId} s.r.o.");
        var job = await seeder.CreateJobAsync(
            hr.AccessToken, company.Company.Id,
            title: $"Senior AI .NET {runId}",
            description: "Vývoj enterprise API",
            requirements: "C#, PostgreSQL, Kubernetes",
            publish: true);

        var candidate = await seeder.RegisterAsync(candidateEmail, "David", "Kandidat", "candidate");
        var cv = await seeder.UploadPdfCvAsync(candidate.AccessToken, "david_backend.pdf");
        var app = await seeder.SubmitApplicationAsync(candidate.AccessToken, job.Id, "Mám 6 let zkušeností s .NET.", [cv.Id]);

        try
        {
            await using var context = await fixture.CreateContextAsync();
            var page = await context.NewPageAsync();

            var succeededId = Guid.NewGuid();
            var failedId = Guid.NewGuid();
            var postCount = 0;

            if (!fixture.UseRealAi)
            {
                await page.RouteAsync(
                new Regex(@"/api/companies/[^/]+/applications/[^/]+/cv-reviews([/?].*)?$"),
                async route =>
                {
                    var now = DateTimeOffset.UtcNow;
                    var method = route.Request.Method;

                    object SucceededPayload() => new
                    {
                        id = succeededId,
                        applicationId = app.Id,
                        companyId = company.Company.Id,
                        candidateId = candidate.User.Id,
                        documentId = cv.Id,
                        documentKind = "cv",
                        requestedByMemberId = company.Membership.Id,
                        status = "succeeded",
                        provider = "Gemini",
                        model = "gemini-3.8-flash",
                        promptVersion = "v1",
                        jobRequirementsSnapshot = new
                        {
                            title = $"Senior AI .NET {runId}",
                            description = "Vývoj enterprise API",
                            requirements = "C#, PostgreSQL, Kubernetes",
                            location = "Praha",
                            workMode = "hybrid",
                            employmentType = "full_time"
                        },
                        score = 94,
                        result = new
                        {
                            summary = "Velmi vysoká shoda pro seniorní .NET pozici.",
                            matchingSkills = new[] { "C#", "PostgreSQL" },
                            missingRequirements = new[] { "Produkční Kubernetes" },
                            strengths = new[] { "Silná architektura API" },
                            risksOrGaps = new[] { "Méně zkušeností s orchestrací kontejnerů" },
                            suggestedInterviewQuestions = new[] { "Jak řešíte transakční izolaci v PostgreSQL?" },
                            overallRecommendation = "Pozvat k technickému pohovoru"
                        },
                        errorMessage = (string?)null,
                        createdAt = now.AddMinutes(-1),
                        completedAt = now.AddMinutes(-1),
                        updatedAt = now.AddMinutes(-1)
                    };

                    object FailedPayload() => new
                    {
                        id = failedId,
                        applicationId = app.Id,
                        companyId = company.Company.Id,
                        candidateId = candidate.User.Id,
                        documentId = cv.Id,
                        documentKind = "cv",
                        requestedByMemberId = company.Membership.Id,
                        status = "failed",
                        provider = "Gemini",
                        model = "gemini-3.8-flash",
                        promptVersion = "v1",
                        jobRequirementsSnapshot = new
                        {
                            title = $"Senior AI .NET {runId}",
                            description = "Vývoj enterprise API",
                            requirements = "C#, PostgreSQL, Kubernetes",
                            location = "Praha",
                            workMode = "hybrid",
                            employmentType = "full_time"
                        },
                        score = (short?)null,
                        result = (object?)null,
                        errorMessage = "AI služba Gemini je momentálně dočasně přetížená (503).",
                        createdAt = now,
                        completedAt = now,
                        updatedAt = now
                    };

                    if (method == "POST")
                    {
                        postCount++;
                        var payload = postCount == 1 ? SucceededPayload() : FailedPayload();
                        await route.FulfillAsync(new RouteFulfillOptions
                        {
                            Status = 200,
                            ContentType = "application/json",
                            Body = JsonSerializer.Serialize(payload)
                        });
                        return;
                    }

                    if (route.Request.Url.EndsWith($"/{succeededId}", StringComparison.OrdinalIgnoreCase))
                    {
                        await route.FulfillAsync(new RouteFulfillOptions
                        {
                            Status = 200,
                            ContentType = "application/json",
                            Body = JsonSerializer.Serialize(SucceededPayload())
                        });
                        return;
                    }

                    if (route.Request.Url.EndsWith($"/{failedId}", StringComparison.OrdinalIgnoreCase))
                    {
                        await route.FulfillAsync(new RouteFulfillOptions
                        {
                            Status = 200,
                            ContentType = "application/json",
                            Body = JsonSerializer.Serialize(FailedPayload())
                        });
                        return;
                    }

                    var summaries = new List<object>();
                    if (postCount >= 2)
                    {
                        summaries.Add(new
                        {
                            id = failedId,
                            applicationId = app.Id,
                            documentId = cv.Id,
                            requestedByMemberId = company.Membership.Id,
                            status = "failed",
                            score = (short?)null,
                            createdAt = now,
                            completedAt = now
                        });
                    }
                    if (postCount >= 1)
                    {
                        summaries.Add(new
                        {
                            id = succeededId,
                            applicationId = app.Id,
                            documentId = cv.Id,
                            requestedByMemberId = company.Membership.Id,
                            status = "succeeded",
                            score = (short)94,
                            createdAt = now.AddMinutes(-1),
                            completedAt = now.AddMinutes(-1)
                        });
                    }

                    await route.FulfillAsync(new RouteFulfillOptions
                    {
                        Status = 200,
                        ContentType = "application/json",
                        Body = JsonSerializer.Serialize(summaries)
                    });
                });
            }

            await PortalUiHelpers.LoginViaUiAsync(page, hrEmail);
            await page.WaitForURLAsync("**/account");

            await page.GetByRole(AriaRole.Link, new() { Name = "Správa pozic" }).ClickAsync();
            await page.Locator("tbody tr", new() { HasTextString = $"Senior AI .NET {runId}" })
                .GetByRole(AriaRole.Link, new() { Name = "Uchazeči" }).ClickAsync();
            await page.Locator("tbody tr", new() { HasTextString = "David Kandidat" })
                .GetByRole(AriaRole.Link, new() { Name = "Detail a nábor" }).ClickAsync();

            var aiSection = page.Locator("section", new()
            {
                Has = page.GetByRole(AriaRole.Heading, new() { Name = "AI analýza shody s pracovní nabídkou" })
            });

            await aiSection.GetByRole(AriaRole.Button, new() { Name = "Spustit AI analýzu shody" }).ClickAsync();

            var reviewCard = aiSection.Locator("article.review-item");
            await Expect(reviewCard).ToBeVisibleAsync(new() { Timeout = 30_000 });
            await Expect(reviewCard).ToContainTextAsync("Dokončeno");

            if (!fixture.UseRealAi)
            {
                await Expect(reviewCard).ToContainTextAsync("Shoda: 94 / 100");
                await Expect(reviewCard).ToContainTextAsync("Pozvat k technickému pohovoru");
                await Expect(reviewCard).ToContainTextAsync("Produkční Kubernetes");
                await Expect(reviewCard).ToContainTextAsync("Jak řešíte transakční izolaci v PostgreSQL?");

                await reviewCard.Locator("details summary").ClickAsync();
                await Expect(reviewCard.Locator("details")).ToContainTextAsync("C#, PostgreSQL, Kubernetes");

                await aiSection.GetByRole(AriaRole.Button, new() { Name = "Spustit AI analýzu shody" }).ClickAsync();
                await Expect(reviewCard).ToContainTextAsync("Chyba");
                await Expect(reviewCard.Locator("p[role='alert']")).ToContainTextAsync("dočasně přetížená (503)");

                await aiSection.Locator("#ai-match-history").SelectOptionAsync(succeededId.ToString());
                await Expect(reviewCard).ToContainTextAsync("Shoda: 94 / 100");
            }
        }
        finally
        {
            await seeder.CloseJobsSafelyAsync(hr.AccessToken, company.Company.Id, [job.Id]);
        }
    }
}
