using System.Globalization;
using System.Threading.RateLimiting;

namespace Tradeground.Api.Security;

/// <summary>
/// Slows down anyone trying room codes that don't exist, so nobody can find other people's rooms by guessing.
/// </summary>
/// <remarks>
/// <para>
/// A room code is six characters from 31, about 887 million codes, and at most 500 rooms are open. Each
/// guess has about a one-in-1.8-million chance, so guessing only works at volume. The general API limit
/// (100 a second) would still allow a hit every few hours from one address.
/// </para>
/// <para>
/// So misses are counted separately. Every lookup that finds no room takes a token from the address's
/// bucket (30, refilling at 10 a minute). With the bucket empty, every room lookup from that address is
/// refused with 429 until it refills, even for codes that exist, so a script can't keep testing guesses.
/// A class mistyping the code on the board uses a handful and never notices. Finding a room you were given
/// the code for costs nothing: only misses count.
/// </para>
/// <para>
/// Used by the HTTP room endpoints (through <see cref="RoomLookupFilter"/>) and by the live hub, which looks
/// rooms up by code too.
/// </para>
/// </remarks>
public sealed class CodeGuessLimiter : IDisposable
{
    private readonly PartitionedRateLimiter<string> _misses;

    public CodeGuessLimiter(RateLimitSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var perMinute = Math.Max(1, settings.MissedCodesPerMinute);
        RetryAfterSeconds = (int)Math.Ceiling(60.0 / perMinute);
        _misses = PartitionedRateLimiter.Create<string, string>(client => RateLimitPartition.GetTokenBucketLimiter(
            client,
            _ => new TokenBucketRateLimiterOptions
            {
                TokenLimit = Math.Max(1, settings.MissedCodesBurst),
                TokensPerPeriod = 1,
                ReplenishmentPeriod = TimeSpan.FromMinutes(1) / perMinute,
                QueueLimit = 0,
            }));
    }

    /// <summary>How long until one more guess is allowed: the time one token takes to come back.</summary>
    public int RetryAfterSeconds { get; }

    /// <summary>True when this address has used up its misses: refuse its room lookups for now.</summary>
    public bool IsBlocked(string client) => (_misses.GetStatistics(client)?.CurrentAvailablePermits ?? 1) <= 0;

    /// <summary>Counts one lookup that found no room.</summary>
    public void RecordMiss(string client)
    {
        using var lease = _misses.AttemptAcquire(client);
    }

    /// <summary>The 429 answer for an address that has run out of guesses.</summary>
    public IResult TooManyGuesses(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        http.Response.Headers.RetryAfter = RetryAfterSeconds.ToString(CultureInfo.InvariantCulture);
        return Results.Problem(
            title: "Too many wrong room codes",
            detail: "Lots of room codes from this connection didn't match a room. Check the code and try again in a minute.",
            statusCode: StatusCodes.Status429TooManyRequests);
    }

    public void Dispose() => _misses.Dispose();
}

/// <summary>
/// Put on a group of room endpoints: refuses lookups from an address that has run out of guesses, and counts
/// every lookup by code that ends in 404 Not Found. Endpoints without a {code} (creating a room) pass straight through.
/// </summary>
public sealed class RoomLookupFilter(CodeGuessLimiter guesses) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var http = context.HttpContext;
        if (!http.Request.RouteValues.ContainsKey("code"))
        {
            return await next(context);
        }

        var client = ClientAddress.KeyFor(http);
        if (guesses.IsBlocked(client))
        {
            return guesses.TooManyGuesses(http);
        }

        var result = await next(context);
        if (result is IStatusCodeHttpResult { StatusCode: StatusCodes.Status404NotFound })
        {
            guesses.RecordMiss(client);
        }

        return result;
    }
}
