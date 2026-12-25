using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Json;
using Tradeground.Api.Accounts;
using Tradeground.Api.Charts;
using Tradeground.Api.Endpoints;
using Tradeground.Api.History;
using Tradeground.Api.Hubs;
using Tradeground.Api.Records;
using Tradeground.Api.Rooms;
using Tradeground.Contracts;
using Tradeground.Game;
using Tradeground.Game.Charts;
using Tradeground.Game.History;

var builder = WebApplication.CreateBuilder(args);

// Enums travel as "Buy"/"Sell" instead of 0/1: readable, and safe if the enum is reordered.
builder.Services.Configure<JsonOptions>(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services
    .AddSignalR()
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
builder.Services.AddSingleton<IGameRecords, NoGameRecords>();
builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks();

// Optional accounts (Accounts/AccountSetup.cs). Switched on only when ConnectionStrings:Tradeground is
// set: then Identity, the sign-in cookie and the database are added, and saved games replace
// NoGameRecords. Without it, the app runs for guests exactly as before.
builder.AddAccounts();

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

// Security headers on every response. The site loads nothing from other origins (fonts are served
// from here), so the policy is strict: only this origin, ever. That blocks injected scripts, and no
// third party learns a player's IP address. 'wasm-unsafe-eval' is the one extra permission Blazor
// needs: it lets the browser compile the .NET runtime, which is WebAssembly, not script.
app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    headers.ContentSecurityPolicy =
        "default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; img-src 'self' data:; " +
        "base-uri 'self'; form-action 'self'; frame-ancestors 'none'";
    headers.XContentTypeOptions = "nosniff";
    headers["Referrer-Policy"] = "no-referrer";
    await next(context);
});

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

// Optional accounts: updates the database schema, then reads the sign-in cookie on every request
// that reaches an endpoint. Does nothing when accounts are off.
await app.UseAccountsAsync();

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
