using System.Collections.Concurrent;
using Tradeground.Api.Rooms;
using Tradeground.Game.Charts;

namespace Tradeground.Api.Charts;

/// <summary>
/// Holds solo Chart Replay runs in memory, keyed by a random secret.
/// </summary>
/// <remarks>
/// <para>
/// A solo run has exactly one player, so a simple lock per run is enough. The multiplayer
/// rooms need the heavier actor model because many players hit one room at once.
/// Idle runs are swept away so memory can't grow forever.
/// </para>
/// <para>
/// Two caps, and neither ever turns a player away. A run is only worth keeping while someone is playing
/// it, so when there's no room the least recently used run is dropped to make space: first the same
/// address's own (almost always a tab left open, or a page reloaded), and at the server-wide cap the
/// oldest anywhere. Its player, if they come back, just gets a new chart. Without the per-address cap,
/// three scripts starting runs as fast as the rate limit allows would fill all 10,000 places and push
/// every real player's run out; with it, that takes over thirty addresses.
/// </para>
/// </remarks>
public sealed class ChartRunStore(ChartLibrary library, TimeProvider time)
{
    public const int MaxRuns = 10_000;

    /// <summary>A class of 30 behind one school address, each reloading a few times, and plenty to spare.</summary>
    public const int MaxRunsPerClient = 300;

    public static readonly TimeSpan IdleTimeout = TimeSpan.FromHours(2);

    private readonly ConcurrentDictionary<string, Entry> _runs = new(StringComparer.Ordinal);

    public ChartLibrary Library => library;

    public int Count => _runs.Count;

    /// <summary>Starts a new run for <paramref name="owner"/> (a client address), making space if it has to.</summary>
    public (string Key, ChartRun Run) Start(ulong seed, string owner)
    {
        SweepIdle();

        // Scans every run: at most 10,000, and starting a run is rate limited, so this stays cheap and
        // needs no second index to keep in step.
        var mine = _runs.Where(r => r.Value.Owner == owner).ToList();
        if (mine.Count >= MaxRunsPerClient)
        {
            RemoveLeastRecentlyUsed(mine);
        }
        else if (_runs.Count >= MaxRuns)
        {
            RemoveLeastRecentlyUsed(_runs);
        }

        var key = Secrets.NewToken();
        var run = new ChartRun(library, seed);
        _runs[key] = new Entry(run, owner, time.GetUtcNow());
        return (key, run);
    }

    /// <summary>Runs <paramref name="work"/> on the run while holding its lock. Null if the key is unknown.</summary>
    public T? Use<T>(string? key, Func<ChartRun, T> work)
        where T : class
    {
        if (string.IsNullOrEmpty(key) || !_runs.TryGetValue(key, out var entry))
        {
            return null;
        }

        lock (entry)
        {
            entry.LastUsed = time.GetUtcNow();
            return work(entry.Run);
        }
    }

    private void RemoveLeastRecentlyUsed(IEnumerable<KeyValuePair<string, Entry>> runs)
    {
        if (runs.MinBy(r => r.Value.LastUsed) is { Key: not null } oldest)
        {
            _runs.TryRemove(oldest.Key, out _);
        }
    }

    private void SweepIdle()
    {
        var cutoff = time.GetUtcNow() - IdleTimeout;
        foreach (var (key, entry) in _runs)
        {
            if (entry.LastUsed < cutoff)
            {
                _runs.TryRemove(key, out _);
            }
        }
    }

    private sealed class Entry(ChartRun run, string owner, DateTimeOffset lastUsed)
    {
        private long _lastUsedTicks = lastUsed.UtcTicks;

        public ChartRun Run { get; } = run;

        /// <summary>The client address that started the run (see ClientAddress).</summary>
        public string Owner { get; } = owner;

        /// <summary>
        /// Written under the run's lock but read without it by the sweep and the eviction, so it is kept as
        /// ticks and read with Volatile: a DateTimeOffset is too big to be written in one step.
        /// </summary>
        public DateTimeOffset LastUsed
        {
            get => new(Volatile.Read(ref _lastUsedTicks), TimeSpan.Zero);
            set => Volatile.Write(ref _lastUsedTicks, value.UtcTicks);
        }
    }
}
