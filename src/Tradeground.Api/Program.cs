using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.SignalR;
using Tradeground.Api;
using Tradeground.Api.Accounts;
using Tradeground.Api.Charts;
using Tradeground.Api.Endpoints;
using Tradeground.Api.History;
using Tradeground.Api.Hubs;
using Tradeground.Api.Records;
using Tradeground.Api.Rooms;
using Tradeground.Api.Security;
using Tradeground.Contracts;
using Tradeground.Game;
using Tradeground.Game.Charts;
using Tradeground.Game.History;

var builder = WebApplication.CreateBuilder(args);

// Enums travel as "Buy"/"Sell" instead of 0/1: readable, and safe if the enum is reordered.
builder.Services.Configure<JsonOptions>(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
// The hub's own limits (Hubs/HubLimits.cs): connections per address and for the whole server, and calls per second.
builder.Services
    .AddSignalR(o => o.AddFilter<HubLimitFilter>())
    .AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()));

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(_ => ModeCatalog.LoadBuiltIn());
builder.Services.AddSingleton<RoomRegistry>();
builder.Services.AddSingleton(_ => ChartLibrary.LoadBuiltIn());
builder.Services.AddSingleton<ChartRunStore>();
builder.Services.AddSingleton<ChartHighlights>();
builder.Services.AddSingleton(_ => HistoryLibrary.LoadBuiltIn());
builder.Services.AddSingleton<HistoryRoomRegistry>();
builder.Services.AddSingleton<HistoryTicker>();
builder.Services.AddSingleton<HubLimits>();
builder.Services.AddSingleton<HubLimitFilter>();
builder.Services.AddSingleton<CodeGuessLimiter>();
builder.Services.AddSingleton<LeaderboardCache>();
builder.Services.AddSingleton<IGameRecords, NoGameRecords>();
// Reads the market data above in the background once the server is up, so no visitor waits for it.
builder.Services.AddHostedService<MarketDataWarmup>();
builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks();

// Optional accounts (Accounts/AccountSetup.cs). Switched on only when ConnectionStrings:Tradeground is
// set: then Identity, the sign-in cookie and the database are added, and saved games replace
// NoGameRecords. Without it, the app runs for guests exactly as before.
builder.AddAccounts();

// Security (Security/): the real client address behind Azure's proxy, HSTS, a cap on request size, and
// per-client rate limits on starting games and trading. Always on, with or without accounts.
builder.AddSecurity();
builder.AddRateLimits();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

// Turns a full room mailbox into 503 + Retry-After instead of a 500.
app.Use(async (context, next) =>
{
    try
    {
        await next(context);
    }
    catch (RoomBusyException)
    {
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        context.Response.Headers.RetryAfter = "1";
    }
});

// The real client address and HTTPS behind Azure's proxy, HSTS, and the security headers (the strict
// Content-Security-Policy and the rest) on every response. See Security/SecurityHeaders.cs.
app.UseSecurity();

// The fonts never change, so browsers may keep them for a week instead of asking again on every
// visit. Set just before the response goes out, so it replaces the "no-cache" MapStaticAssets gives
// every file whose name has no fingerprint (see below).
app.Use((context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/fonts"))
    {
        context.Response.OnStarting(() =>
        {
            context.Response.Headers.CacheControl = "public, max-age=604800";
            return Task.CompletedTask;
        });
    }

    return next(context);
});

// Optional accounts: updates the database schema in the background (API requests wait for it), then
// reads the sign-in cookie on every request that reaches an endpoint. Does nothing when accounts are off.
await app.UseAccountsAsync();

// Per-client rate limits (Security/RateLimits.cs). The page and its files are never limited (only /api
// requests count), and this comes after sign-in, so the password limit sits behind the same pipeline as before.
app.UseRateLimits();

// The browser app (Tradeground.Web, Blazor WebAssembly) is served from here: one origin, one
// container. MapStaticAssets serves the files the build listed, and the build already compressed each
// one with Brotli and gzip, so the browser downloads the small copy and the server does no work.
// Caching keeps a deploy from ever being half-old:
//   - Files with a fingerprint (a hash of their content) in the name, such as
//     dotnet.native.rw4kynp763.wasm, are cached for a year: new content gets a new name.
//   - Files without one (index.html, the css, blazor.webassembly.js, dotnet.js) are "no-cache": the
//     browser asks every time and gets a tiny "304 Not Modified" when nothing changed. dotnet.js holds
//     the list of fingerprinted names, so a new deploy is picked up on the next load.
app.MapStaticAssets();

app.MapHealthChecks("/health");
app.MapHub<MarketHub>(MarketEvents.HubPath);
app.MapRoomEndpoints();
app.MapChartEndpoints();
app.MapAccountEndpoints();
app.MapHistoryEndpoints();

// Unknown API addresses are a 404, never the web page. Every other unknown address loads the app,
// whose router handles it (/chart, /play/ABC123 ...), so deep links and refreshes work.
app.MapFallback("/api/{**path}", () => Results.NotFound());
// "no-cache" here too: without it a browser may guess how long to keep the page and show an old one.
app.MapFallbackToFile("index.html", new StaticFileOptions
{
    OnPrepareResponse = context => context.Context.Response.Headers.CacheControl = "no-cache",
});

app.Run();

/// <summary>Exposed so integration tests can boot the real app with WebApplicationFactory.</summary>
public partial class Program
{
}
