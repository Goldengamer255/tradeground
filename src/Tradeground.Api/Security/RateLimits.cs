using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Tradeground.Contracts;

namespace Tradeground.Api.Security;

/// <summary>
/// The limits that stop one script from using up the server: how fast one client may start games, trade,
/// and call the API at all. Always on, with or without accounts.
/// </summary>
/// <remarks>
/// <para>
/// Every limit is per client address (see <see cref="ClientAddress"/>), and every limit is a token bucket:
/// a client starts with a full bucket of tokens, each request takes one, and the bucket refills at a steady
/// rate. That allows a burst (a whole class pressing "Play" in the same second) but not a flood that keeps
/// going. A request with no token left gets 429 Too Many Requests, a Retry-After header saying how many
/// seconds to wait, and a plain-English ProblemDetails body.
/// </para>
/// <para>
/// The defaults are generous because a whole school shares one address: 30 students starting games at
/// once, joining a room, and trading all lesson long must never notice them. Each can be changed in
/// configuration under "RateLimits" (tests use that to set tiny limits).
/// </para>
/// </remarks>
public static partial class RateLimits
{
    /// <summary>Anything that creates something on the server: a game, a room, a seat in a room.</summary>
    public const string NewGamePolicy = "new-game";

    /// <summary>Orders, cancels, stop-losses and host actions inside a game.</summary>
    public const string TradingPolicy = "trading";

    /// <summary>
    /// Reads that make the database do real work for one player (the dashboard ranks them against every
    /// other player). Far more than a person refreshes; far less than a script hammering it.
    /// </summary>
    public const string DashboardPolicy = "dashboard";

    public static WebApplicationBuilder AddRateLimits(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var settings = builder.Configuration.GetSection("RateLimits").Get<RateLimitSettings>() ?? new RateLimitSettings();

        // The same numbers for the limits that live outside the rate-limiting middleware: the live hub
        // (Hubs/HubLimits.cs) and guessed room codes (Security/CodeGuessLimiter.cs).
        builder.Services.AddSingleton(settings);

        // AddRateLimiter can be called more than once; each call adds to the same options. Accounts add
        // their password-attempts policy the same way (Accounts/AccountSetup.cs).
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = WriteTooManyRequestsAsync;

            options.AddPolicy(NewGamePolicy, http => RateLimitPartition.GetTokenBucketLimiter(
                ClientAddress.KeyFor(http),
                _ => Bucket(settings.NewGamesBurst, settings.NewGamesPerMinute, TimeSpan.FromMinutes(1))));

            options.AddPolicy(TradingPolicy, http => RateLimitPartition.GetTokenBucketLimiter(
                ClientAddress.KeyFor(http),
                _ => Bucket(settings.TradesBurst, settings.TradesPerSecond, TimeSpan.FromSeconds(1))));

            options.AddPolicy(DashboardPolicy, http => RateLimitPartition.GetTokenBucketLimiter(
                ClientAddress.KeyFor(http),
                _ => Bucket(settings.DashboardBurst, settings.DashboardPerMinute, TimeSpan.FromMinutes(1))));

            // A ceiling on every API request, on top of the policies above. Reading a room is cheap, but each
            // read still queues on that room's single worker, so a flood of reads could fill the room's
            // mailbox and make it answer "busy" to everyone else. The live hub's address counts too: opening
            // a live connection is an HTTP request (and a long-polling client keeps making them), so a script
            // can't open connections faster than it can call the API. Static files and the web page aren't
            // counted: they never touch a room.
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http =>
                http.Request.Path.StartsWithSegments("/api") || http.Request.Path.StartsWithSegments(MarketEvents.HubPath)
                    ? RateLimitPartition.GetTokenBucketLimiter(
                        ClientAddress.KeyFor(http),
                        _ => Bucket(settings.ApiRequestsBurst, settings.ApiRequestsPerSecond, TimeSpan.FromSeconds(1)))
                    : RateLimitPartition.GetNoLimiter("not-api"));
        });

        return builder;
    }

    /// <summary>
    /// Switches the limits on. Must come after the static files (which are never limited) and is the only
    /// place UseRateLimiter is called, so no request is ever counted twice.
    /// </summary>
    public static WebApplication UseRateLimits(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.UseRateLimiter();
        return app;
    }

    /// <summary>
    /// A bucket that holds <paramref name="burst"/> tokens and gets <paramref name="refill"/> more every
    /// <paramref name="period"/>. QueueLimit 0: an over-the-limit request is answered at once, never held
    /// waiting (which would tie up the server for the very client being slowed down).
    /// </summary>
    private static TokenBucketRateLimiterOptions Bucket(int burst, int refill, TimeSpan period) => new()
    {
        TokenLimit = Math.Max(1, burst),
        TokensPerPeriod = Math.Max(1, refill),
        ReplenishmentPeriod = period,
        QueueLimit = 0,
    };

    private static async ValueTask WriteTooManyRequestsAsync(OnRejectedContext context, CancellationToken cancellationToken)
    {
        // The limiter knows when the next token arrives; tell the client exactly that (at least a second).
        var seconds = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter)
            ? Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds))
            : 60;

        var http = context.HttpContext;
        http.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);

        // Logged without the address: enough to notice a problem, nothing personal kept.
        var logger = http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(RateLimits));
        LogRejected(logger, http.Request.Method, http.Request.Path);

        await Results.Problem(
                title: "Too many requests",
                detail: seconds == 1
                    ? "Too many requests from this connection. Wait a second and try again."
                    : string.Create(CultureInfo.InvariantCulture, $"Too many requests from this connection. Wait {seconds} seconds and try again."),
                statusCode: StatusCodes.Status429TooManyRequests)
            .ExecuteAsync(http);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Rate limit reached for {Method} {Path}.")]
    private static partial void LogRejected(ILogger logger, string method, string path);
}

/// <summary>The numbers behind each limit, per client address. Bound from the "RateLimits" configuration section.</summary>
public sealed class RateLimitSettings
{
    /// <summary>Games, rooms and seats a client can create in one go: a class of 30 starting two games each.</summary>
    public int NewGamesBurst { get; set; } = 100;

    /// <summary>After the burst, one more every two seconds.</summary>
    public int NewGamesPerMinute { get; set; } = 30;

    /// <summary>Orders, cancels and stop-losses in one go.</summary>
    public int TradesBurst { get; set; } = 200;

    /// <summary>After the burst: more than a whole class can click, far less than a script can send.</summary>
    public int TradesPerSecond { get; set; } = 40;

    /// <summary>Any API request at all, in one go.</summary>
    public int ApiRequestsBurst { get; set; } = 1_000;

    /// <summary>After the burst: every page in a busy classroom refreshing at once still fits.</summary>
    public int ApiRequestsPerSecond { get; set; } = 100;

    /// <summary>Dashboard loads in one go: a class of 30 opening theirs at the same moment, twice.</summary>
    public int DashboardBurst { get; set; } = 60;

    /// <summary>After the burst, one every two seconds.</summary>
    public int DashboardPerMinute { get; set; } = 30;

    /// <summary>
    /// Live connections one address may hold open at once. Each open game page holds one, so this is a
    /// class of 30 with three tabs each, and then some.
    /// </summary>
    public int HubConnectionsPerClient { get; set; } = 100;

    /// <summary>
    /// Live connections the whole server holds. Each costs a little memory for as long as it is open; the
    /// container has half a gigabyte.
    /// </summary>
    public int HubConnectionsTotal { get; set; } = 2_000;

    /// <summary>
    /// Calls over the live connection in one go. A page makes one when it opens (to subscribe to its room),
    /// so a whole class loading at once fits easily.
    /// </summary>
    public int HubCallsBurst { get; set; } = 60;

    /// <summary>After the burst.</summary>
    public int HubCallsPerSecond { get; set; } = 10;

    /// <summary>
    /// Room codes that don't exist an address may try in one go. A class mistyping a code on the board
    /// makes a handful; a script guessing codes makes thousands.
    /// </summary>
    public int MissedCodesBurst { get; set; } = 30;

    /// <summary>After the burst. With 31^6 possible codes and at most 500 rooms, this makes guessing hopeless.</summary>
    public int MissedCodesPerMinute { get; set; } = 10;
}
