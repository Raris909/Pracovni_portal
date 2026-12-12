using Microsoft.Playwright;

[assembly: Xunit.AssemblyTrait("Category", "E2E")]

namespace Portal.E2E.Tests;

[CollectionDefinition(Name)]
public sealed class E2ECollection : ICollectionFixture<PlaywrightFixture>
{
    public const string Name = "Portal E2E";
}

public sealed class PlaywrightFixture : IAsyncLifetime
{
    private IPlaywright? _playwright;

    public IBrowser Browser { get; private set; } = default!;

    public string BaseUrl { get; } =
        (Environment.GetEnvironmentVariable("PORTAL_E2E_BASE_URL") ?? "https://localhost").TrimEnd('/');

    public bool UseRealAi { get; } =
        string.Equals(Environment.GetEnvironmentVariable("PORTAL_E2E_REAL_AI"), "true", StringComparison.OrdinalIgnoreCase);

    public async Task InitializeAsync()
    {
        var headless = !string.Equals(
            Environment.GetEnvironmentVariable("PORTAL_E2E_HEADLESS"),
            "false",
            StringComparison.OrdinalIgnoreCase);

        _playwright = await Playwright.CreateAsync();
        Browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
        {
            Headless = headless,
            SlowMo = headless ? 0 : 150
        });
    }

    public async Task<IBrowserContext> CreateContextAsync()
    {
        var context = await Browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = BaseUrl,
            IgnoreHTTPSErrors = true,
            Locale = "cs-CZ",
            ViewportSize = new ViewportSize { Width = 1440, Height = 900 }
        });

        context.SetDefaultTimeout(20_000);
        return context;
    }

    public async Task DisposeAsync()
    {
        if (Browser is not null)
            await Browser.DisposeAsync();

        _playwright?.Dispose();
    }
}
