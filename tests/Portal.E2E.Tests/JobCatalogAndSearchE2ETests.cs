using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Portal.E2E.Tests;

[Collection(E2ECollection.Name)]
public sealed class JobCatalogAndSearchE2ETests(PlaywrightFixture fixture)
{
    [Fact]
    public async Task PublicCatalog_FiltersByQueryLocationModeEmploymentSalary_SortsAndResets()
    {
        var marker = $"cat{Guid.NewGuid():N}"[..12];
        using var seeder = new PortalApiSeeder(fixture.BaseUrl);
        var hr = await seeder.RegisterAsync(PortalUiHelpers.UniqueEmail("cat-hr"), "Martin", "Kral", "company");
        var company = await seeder.CreateCompanyAsync(hr.AccessToken, $"Catalog {marker} s.r.o.");
        var createdJobIds = new List<Guid>();

        try
        {
            var now = DateTimeOffset.UtcNow;

            var jobHigh = await seeder.CreateJobAsync(
                hr.AccessToken, company.Company.Id,
                title: $"Architekt .NET {marker}",
                description: "Návrh cloudové architektury",
                location: "Praha 4",
                workMode: "hybrid",
                employmentType: "full_time",
                salaryMin: 110_000,
                salaryMax: 140_000,
                salaryCurrency: "CZK",
                salaryPeriod: "month",
                applicationDeadline: now.AddDays(40),
                publish: true);
            createdJobIds.Add(jobHigh.Id);

            var jobSoon = await seeder.CreateJobAsync(
                hr.AccessToken, company.Company.Id,
                title: $"Medior .NET {marker}",
                description: "Vývoj REST API",
                location: "Praha 1",
                workMode: "hybrid",
                employmentType: "full_time",
                salaryMin: 80_000,
                salaryMax: 95_000,
                salaryCurrency: "CZK",
                salaryPeriod: "month",
                applicationDeadline: now.AddDays(5),
                publish: true);
            createdJobIds.Add(jobSoon.Id);

            var jobBrnoContract = await seeder.CreateJobAsync(
                hr.AccessToken, company.Company.Id,
                title: $"Kontraktor DevOps {marker}",
                description: "Správa Kubernetes",
                location: "Brno",
                workMode: "remote",
                employmentType: "contract",
                salaryMin: 150_000,
                salaryCurrency: "CZK",
                salaryPeriod: "month",
                applicationDeadline: now.AddDays(15),
                publish: true);
            createdJobIds.Add(jobBrnoContract.Id);

            var draftJob = await seeder.CreateJobAsync(
                hr.AccessToken, company.Company.Id,
                title: $"Neveřejný koncept {marker}",
                location: "Praha",
                workMode: "hybrid",
                employmentType: "full_time",
                publish: false);
            createdJobIds.Add(draftJob.Id);

            await using var context = await fixture.CreateContextAsync();
            var page = await context.NewPageAsync();
            await PortalUiHelpers.OpenAppAsync(page, "/");

            await page.FillAsync("#search-q", marker);
            await page.GetByRole(AriaRole.Button, new() { Name = "Vyhledat" }).ClickAsync();

            var rows = page.Locator("ul.job-list li a.job-row");
            await Expect(rows).ToHaveCountAsync(3);
            await Expect(page.Locator("ul.job-list")).Not.ToContainTextAsync("Neveřejný koncept");

            await page.FillAsync("#filter-location", "Praha");
            await page.Locator("label.mode-option", new() { HasTextString = "Hybridní" }).ClickAsync();
            await page.SelectOptionAsync("#filter-employment", "full_time");
            await page.FillAsync("#filter-salary", "100000");
            await page.GetByRole(AriaRole.Button, new() { Name = "Použít filtry" }).ClickAsync();

            await Expect(rows).ToHaveCountAsync(1);
            await Expect(rows.First).ToContainTextAsync($"Architekt .NET {marker}");

            await page.FillAsync("#filter-salary", "85000");
            await page.GetByRole(AriaRole.Button, new() { Name = "Použít filtry" }).ClickAsync();
            await Expect(rows).ToHaveCountAsync(2);

            await page.SelectOptionAsync("#filter-sort", "salary_desc");
            await Expect(rows.Nth(0)).ToContainTextAsync($"Architekt .NET {marker}");
            await Expect(rows.Nth(1)).ToContainTextAsync($"Medior .NET {marker}");

            await page.SelectOptionAsync("#filter-sort", "deadline_asc");
            await Expect(rows.Nth(0)).ToContainTextAsync($"Medior .NET {marker}");
            await Expect(rows.Nth(1)).ToContainTextAsync($"Architekt .NET {marker}");

            await PortalUiHelpers.OpenAppAsync(page, $"/?q={marker}&workMode=remote&employmentType=contract&location=Brno");
            await Expect(rows).ToHaveCountAsync(1);
            await Expect(rows.First).ToContainTextAsync($"Kontraktor DevOps {marker}");

            await page.FillAsync("#filter-salary", "1000000");
            await page.GetByRole(AriaRole.Button, new() { Name = "Použít filtry" }).ClickAsync();
            await Expect(page.Locator(".catalog-state")).ToContainTextAsync("Žádné odpovídající nabídky");

            await page.Locator("#job-filters").GetByRole(AriaRole.Button, new() { Name = "Vymazat filtry" }).ClickAsync();
            await Expect(page.Locator("#search-q")).ToHaveValueAsync("");
            await Expect(page.Locator("#filter-location")).ToHaveValueAsync("");
        }
        finally
        {
            await seeder.CloseJobsSafelyAsync(hr.AccessToken, company.Company.Id, createdJobIds);
        }
    }

    [Fact]
    public async Task PublicCatalog_PaginatesAcrossMoreThanTwentyPublishedOffers()
    {
        var marker = $"pg{Guid.NewGuid():N}"[..10];
        using var seeder = new PortalApiSeeder(fixture.BaseUrl);
        var hr = await seeder.RegisterAsync(PortalUiHelpers.UniqueEmail("page-hr"), "Jana", "Strankova", "company");
        var company = await seeder.CreateCompanyAsync(hr.AccessToken, $"Page {marker} s.r.o.");
        var createdJobIds = new List<Guid>();

        try
        {
            for (var i = 1; i <= 22; i++)
            {
                var job = await seeder.CreateJobAsync(
                    hr.AccessToken,
                    company.Company.Id,
                    title: $"Pozice {i:D2} {marker}",
                    workMode: "remote",
                    employmentType: "full_time",
                    salaryMin: 50_000 + i * 1_000,
                    salaryCurrency: "CZK",
                    salaryPeriod: "month",
                    publish: true);
                createdJobIds.Add(job.Id);
            }

            await using var context = await fixture.CreateContextAsync();
            var page = await context.NewPageAsync();
            await PortalUiHelpers.OpenAppAsync(page, $"/?q={marker}&sort=salary_desc");

            var rows = page.Locator("ul.job-list li a.job-row");
            var pagination = page.Locator("nav.pagination");

            await Expect(rows).ToHaveCountAsync(20);
            await Expect(pagination).ToContainTextAsync("Strana 1");
            await Expect(pagination.GetByRole(AriaRole.Button, new() { Name = "Předchozí" })).ToBeDisabledAsync();
            await Expect(pagination.GetByRole(AriaRole.Button, new() { Name = "Další" })).ToBeEnabledAsync();
            await Expect(rows.First).ToContainTextAsync($"Pozice 22 {marker}");

            await pagination.GetByRole(AriaRole.Button, new() { Name = "Další" }).ClickAsync();
            await Expect(rows).ToHaveCountAsync(2);
            await Expect(pagination).ToContainTextAsync("Strana 2");
            await Expect(pagination.GetByRole(AriaRole.Button, new() { Name = "Předchozí" })).ToBeEnabledAsync();
            await Expect(pagination.GetByRole(AriaRole.Button, new() { Name = "Další" })).ToBeDisabledAsync();
            await Expect(rows.Last).ToContainTextAsync($"Pozice 01 {marker}");

            await pagination.GetByRole(AriaRole.Button, new() { Name = "Předchozí" }).ClickAsync();
            await Expect(rows).ToHaveCountAsync(20);
            await Expect(pagination).ToContainTextAsync("Strana 1");
        }
        finally
        {
            await seeder.CloseJobsSafelyAsync(hr.AccessToken, company.Company.Id, createdJobIds);
        }
    }
}
