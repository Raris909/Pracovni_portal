using System.Text.Json;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Portal.E2E.Tests;

[Collection(E2ECollection.Name)]
public sealed class AiCvReviewE2ETests(PlaywrightFixture fixture)
{
    [Fact]
    public async Task CandidateCanUploadCvAndRunAiReview()
    {
        var email = PortalUiHelpers.UniqueEmail("ai-cv");
        await using var context = await fixture.CreateContextAsync();
        var page = await context.NewPageAsync();

        var reviewId = Guid.NewGuid();
        var docId = Guid.NewGuid();
        var created = false;

        if (!fixture.UseRealAi)
        {
            await page.RouteAsync("**/api/profiles/me/cv-reviews**", async route =>
            {
                var method = route.Request.Method;
                var now = DateTimeOffset.UtcNow;

                if (method == "POST")
                {
                    created = true;
                    await route.FulfillAsync(new RouteFulfillOptions
                    {
                        Status = 200,
                        ContentType = "application/json",
                        Body = JsonSerializer.Serialize(new
                        {
                            id = reviewId,
                            candidateId = Guid.NewGuid(),
                            documentId = docId,
                            documentKind = "cv",
                            status = "succeeded",
                            provider = "Gemini",
                            model = "gemini-3.8-flash",
                            promptVersion = "v1",
                            score = 87,
                            result = new
                            {
                                summary = "Přehledné CV se silným zaměřením na .NET a PostgreSQL.",
                                strengths = new[] { "Jasná struktura zkušeností", "Relevantní tech stack" },
                                improvements = new[] { "Doplnit měřitelné výsledky projektů" },
                                extractedSkills = new[] { "C#", ".NET 10", "PostgreSQL" },
                                sectionFeedback = new[]
                                {
                                    new { sectionName = "Zkušenosti", score = 90, feedback = "Dobře chronologicky seřazeno." }
                                }
                            },
                            errorMessage = (string?)null,
                            createdAt = now,
                            completedAt = now,
                            updatedAt = now
                        })
                    });
                    return;
                }

                if (method == "GET" && route.Request.Url.EndsWith($"/cv-reviews/{reviewId}", StringComparison.OrdinalIgnoreCase))
                {
                    await route.FulfillAsync(new RouteFulfillOptions
                    {
                        Status = 200,
                        ContentType = "application/json",
                        Body = JsonSerializer.Serialize(new
                        {
                            id = reviewId,
                            candidateId = Guid.NewGuid(),
                            documentId = docId,
                            documentKind = "cv",
                            status = "succeeded",
                            provider = "Gemini",
                            model = "gemini-3.8-flash",
                            promptVersion = "v1",
                            score = 87,
                            result = new
                            {
                                summary = "Přehledné CV se silným zaměřením na .NET a PostgreSQL.",
                                strengths = new[] { "Jasná struktura zkušeností", "Relevantní tech stack" },
                                improvements = new[] { "Doplnit měřitelné výsledky projektů" },
                                extractedSkills = new[] { "C#", ".NET 10", "PostgreSQL" },
                                sectionFeedback = new[]
                                {
                                    new { sectionName = "Zkušenosti", score = 90, feedback = "Dobře chronologicky seřazeno." }
                                }
                            },
                            errorMessage = (string?)null,
                            createdAt = now,
                            completedAt = now,
                            updatedAt = now
                        })
                    });
                    return;
                }

                var list = created
                    ? new object[]
                    {
                        new { id = reviewId, documentId = docId, status = "succeeded", score = 87, createdAt = now, completedAt = now }
                    }
                    : Array.Empty<object>();

                await route.FulfillAsync(new RouteFulfillOptions
                {
                    Status = 200,
                    ContentType = "application/json",
                    Body = JsonSerializer.Serialize(list)
                });
            });
        }

        await PortalUiHelpers.RegisterViaUiAsync(page, email, "Marie", "Černá", "candidate");
        await page.GetByRole(AriaRole.Link, new() { Name = "Životopisy" }).ClickAsync();

        await page.SetInputFilesAsync("#cv-file", PortalUiHelpers.CreateValidPdfPayload("marie_cerna_cv.pdf"));
        await page.GetByRole(AriaRole.Button, new() { Name = "Nahrát životopis" }).ClickAsync();
        await Expect(page.Locator("tbody tr", new() { HasTextString = "marie_cerna_cv.pdf" })).ToBeVisibleAsync();

        await page.GetByRole(AriaRole.Button, new() { Name = "Spustit AI hodnocení CV" }).ClickAsync();

        await Expect(page.Locator("article.review-item")).ToBeVisibleAsync(new() { Timeout = 30_000 });
        await Expect(page.Locator("article.review-item")).ToContainTextAsync("Dokončeno");
        await Expect(page.Locator("article.review-item")).ToContainTextAsync("Skóre:");

        if (!fixture.UseRealAi)
        {
            await Expect(page.Locator("article.review-item")).ToContainTextAsync("87 / 100");
            await Expect(page.Locator("article.review-item")).ToContainTextAsync("Doplnit měřitelné výsledky projektů");
        }
    }
}
