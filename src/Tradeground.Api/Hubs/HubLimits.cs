using System.Collections.Concurrent;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.SignalR;
using Tradeground.Api.Security;

namespace Tradeground.Api.Hubs;

/// <summary>
/// The live hub's limits: how many connections one address and the whole server may hold open, and how
/// fast one address may call hub methods.
/// </summary>
/// <remarks>
/// <para>
/// The HTTP rate limits never see what happens inside a live connection: once a WebSocket is open, calls
/// over it are messages, not requests. Without these, one script could open thousands of connections
/// (each holds memory for as long as it stays open) or call Subscribe in a tight loop, and every call
/// queues work on a room's single worker, which could fill its mailbox and make the room answer "busy"
/// to the real players.
/// </para>
/// <para>
/// Counting connections is done by hand (a count per address, plus a total) because a rate limiter counts
/// how often something starts, not how many are open right now. Calls use a token bucket like the HTTP limits.
/// </para>
/// </remarks>
public sealed class HubLimits : IDisposable
{
    private readonly ConcurrentDictionary<string, int> _open = new(StringComparer.Ordinal);
    private readonly PartitionedRateLimiter<string> _calls;
    private readonly int _perClient;
    private readonly int _total;
    private int _openTotal;

    public HubLimits(RateLimitSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _perClient = Math.Max(1, settings.HubConnectionsPerClient);
        _total = Math.Max(1, settings.HubConnectionsTotal);
        _calls = PartitionedRateLimiter.Create<string, string>(client => RateLimitPartition.GetTokenBucketLimiter(
            client,
            _ => new TokenBucketRateLimiterOptions
            {
                TokenLimit = Math.Max(1, settings.HubCallsBurst),
                TokensPerPeriod = Math.Max(1, settings.HubCallsPerSecond),
                ReplenishmentPeriod = TimeSpan.FromSeconds(1),
                QueueLimit = 0,
            }));
    }

    /// <summary>Live connections open right now, across the server.</summary>
    public int OpenConnections => Volatile.Read(ref _openTotal);

    /// <summary>Counts a new connection from <paramref name="client"/>, or returns false if that would go over a cap.</summary>
    public bool TryOpen(string client)
    {
        // Reserve a place in the total first, then in the address's count; undo the first if the second fails.
        if (Interlocked.Increment(ref _openTotal) > _total)
        {
            Interlocked.Decrement(ref _openTotal);
            return false;
        }

        while (true)
        {
            var current = _open.GetValueOrDefault(client);
            if (current >= _perClient)
            {
                Interlocked.Decrement(ref _openTotal);
                return false;
            }

            // Compare-and-swap: only succeeds if nobody else changed the count in between, otherwise try again.
            var swapped = current == 0 ? _open.TryAdd(client, 1) : _open.TryUpdate(client, current + 1, current);
            if (swapped)
            {
                return true;
            }
        }
    }

    /// <summary>Releases a connection counted by <see cref="TryOpen"/>.</summary>
    public void Close(string client)
    {
        while (true)
        {
            var current = _open.GetValueOrDefault(client);
            if (current <= 0)
            {
                return;
            }

            // The last connection removes the entry, so addresses that have gone don't pile up in memory.
            var swapped = current == 1
                ? _open.TryRemove(KeyValuePair.Create(client, 1))
                : _open.TryUpdate(client, current - 1, current);
            if (swapped)
            {
                Interlocked.Decrement(ref _openTotal);
                return;
            }
        }
    }

    /// <summary>Takes one call from the address's allowance; false when it has none left.</summary>
    public bool TryCall(string client)
    {
        using var lease = _calls.AttemptAcquire(client);
        return lease.IsAcquired;
    }

    public void Dispose() => _calls.Dispose();
}

/// <summary>
/// Applies <see cref="HubLimits"/> to every connection and call on the hub. A refused connection or call
/// gets a HubException, whose message SignalR always passes on to the browser.
/// </summary>
public sealed class HubLimitFilter(HubLimits limits) : IHubFilter
{
    // Set only once a connection has been counted, so a connection refused at the door is never "closed" twice.
    private const string CountedAs = "tradeground:client";

    public async ValueTask<object?> InvokeMethodAsync(
        HubInvocationContext invocationContext, Func<HubInvocationContext, ValueTask<object?>> next)
    {
        ArgumentNullException.ThrowIfNull(invocationContext);
        ArgumentNullException.ThrowIfNull(next);

        if (!limits.TryCall(ClientOf(invocationContext.Context)))
        {
            throw new HubException("Too many requests from this connection. Wait a second and try again.");
        }

        return await next(invocationContext);
    }

    public async Task OnConnectedAsync(HubLifetimeContext context, Func<HubLifetimeContext, Task> next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var client = ClientOf(context.Context);
        if (!limits.TryOpen(client))
        {
            throw new HubException("Too many live connections from this address. Close some game tabs and reload.");
        }

        context.Context.Items[CountedAs] = client;
        await next(context);
    }

    public async Task OnDisconnectedAsync(HubLifetimeContext context, Exception? exception, Func<HubLifetimeContext, Exception?, Task> next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        try
        {
            await next(context, exception);
        }
        finally
        {
            if (context.Context.Items.Remove(CountedAs, out var client) && client is string counted)
            {
                limits.Close(counted);
            }
        }
    }

    /// <summary>The same address key as the HTTP limits. A connection always started as an HTTP request, so it has one.</summary>
    internal static string ClientOf(HubCallerContext context) =>
        context.GetHttpContext() is { } http ? ClientAddress.KeyFor(http) : ClientAddress.Unknown;
}
