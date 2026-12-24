using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Playwright;
using Tradeground.Web.Services;

namespace Tradeground.E2E;

/// <summary>
/// Starts the real app on a real port (Kestrel, not the in-memory test server, because a browser
/// needs an actual address) and one headless Chromium shared by every test in the collection.
/// </summary>
public sealed class LiveApp : IAsyncLifetime
{
    private readonly WebApplicationFactory<Program> _factory = new();
    private IPlaywright? _playwright;

    public Uri BaseAddress { get; private set; } = null!;

    public IBrowser Browser { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        // Port 0 = let the OS pick a free port, so tests never clash with a running dev server.
        _factory.UseKestrel(0);
        _factory.StartServer();
        BaseAddress = _factory.ClientOptions.BaseAddress;

        // Downloads Chromium the first time; does nothing when it is already installed.
        var exitCode = Microsoft.Playwright.Program.Main(["install", "chromium"]);
        if (exitCode != 0)
        {
            throw new InvalidOperationException($"Installing Chromium for Playwright failed with exit code {exitCode}.");
        }

        _playwright = await Playwright.CreateAsync();
        Browser = await _playwright.Chromium.LaunchAsync(new() { Headless = true });
    }

    /// <summary>
    /// A fresh browser profile (its own cookies and storage), like a different person on a different
    /// device. Marks the first-time guides as already seen so they don't cover the page; one test
    /// checks the guide on its own.
    /// </summary>
    public async Task<IPage> NewVisitorAsync(bool seenGuides = true)
    {
        var context = await Browser.NewContextAsync(new() { BaseURL = BaseAddress.ToString() });
        if (seenGuides)
        {
            // Playwright injects this through the browser's debugging protocol, so the site's
            // Content Security Policy (no inline scripts) doesn't apply to it.
            var keys = string.Join(',', new[] { HowTo.UpOrDown, HowTo.MarketMaker }.Select(id => $"'tradeground.seen.{id}'"));
            await context.AddInitScriptAsync($"for (const key of [{keys}]) localStorage.setItem(key, '1');");
        }

        var page = await context.NewPageAsync();
        page.SetDefaultTimeout(15_000);
        return page;
    }

    public async Task DisposeAsync()
    {
        if (Browser is not null)
        {
            await Browser.CloseAsync();
        }

        _playwright?.Dispose();
        await _factory.DisposeAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class LiveAppCollection : ICollectionFixture<LiveApp>
{
    public const string Name = "Live app";
}
