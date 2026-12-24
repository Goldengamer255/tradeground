using System.Diagnostics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Microsoft.Playwright;
using Testcontainers.PostgreSql;
using Tradeground.Web.Services;

namespace Tradeground.E2E;

/// <summary>
/// Starts the real app on a real port (Kestrel, not the in-memory test server, because a browser
/// needs an actual address) and one headless Chromium shared by every test in the collection.
/// When Docker is available it also starts a throwaway PostgreSQL, so accounts are switched on.
/// </summary>
public sealed class LiveApp : IAsyncLifetime
{
    private readonly PostgreSqlContainer? _database = Database.Available
        ? new PostgreSqlBuilder("postgres:17-alpine").Build()
        : null;

    private readonly WebApplicationFactory<Program> _root = new();
    private WebApplicationFactory<Program> _factory = null!;
    private IPlaywright? _playwright;

    /// <summary>
    /// The app's clock. It only moves when a test moves it, so a timed Trade Through History game can be
    /// played to the end in a second instead of minutes. Starts at the real time so cookies look normal.
    /// </summary>
    public FakeTimeProvider Clock { get; } = new(DateTimeOffset.UtcNow);

    public Uri BaseAddress { get; private set; } = null!;

    public IBrowser Browser { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        if (_database is not null)
        {
            await _database.StartAsync();
        }

        _factory = _root.WithWebHostBuilder(web =>
        {
            if (_database is not null)
            {
                web.UseSetting("ConnectionStrings:Tradeground", _database.GetConnectionString());
            }

            web.ConfigureServices(services => services.AddSingleton<TimeProvider>(Clock));
        });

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
            var keys = string.Join(',', new[] { HowTo.UpOrDown, HowTo.MarketMaker, HowTo.TradeHistory }.Select(id => $"'tradeground.seen.{id}'"));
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
        await _root.DisposeAsync();
        if (_database is not null)
        {
            await _database.DisposeAsync();
        }
    }
}

/// <summary>A browser test that needs accounts, which need PostgreSQL in Docker.</summary>
public sealed class DatabaseFactAttribute : FactAttribute
{
    public DatabaseFactAttribute()
    {
        if (!Database.Available)
        {
            Skip = "Docker isn't running, so the account tests are skipped. CI always runs them.";
        }
    }
}

public static class Database
{
    private static readonly Lazy<bool> DockerRunning = new(() =>
    {
        try
        {
            using var docker = Process.Start(new ProcessStartInfo("docker", "info")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            });
            if (docker is null)
            {
                return false;
            }

            _ = docker.StandardOutput.ReadToEndAsync();
            _ = docker.StandardError.ReadToEndAsync();
            return docker.WaitForExit(TimeSpan.FromSeconds(20)) && docker.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false; // Docker isn't installed.
        }
    });

    /// <summary>In CI (GitHub sets CI=true) never skip: a missing Docker there should fail loudly.</summary>
    public static bool Available =>
        string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase) || DockerRunning.Value;
}

[CollectionDefinition(Name)]
public sealed class LiveAppCollection : ICollectionFixture<LiveApp>
{
    public const string Name = "Live app";
}
