using System.Collections.Concurrent;

namespace Tradeground.Api.Accounts;

/// <summary>
/// Keeps each leaderboard for <see cref="Lifetime"/> after it is worked out, so the database ranks every
/// player at most once per board in that time, however many people (or scripts) are looking.
/// </summary>
/// <remarks>
/// <para>
/// A board is a GROUP BY over every saved game: the cost grows with the whole table, not with one player.
/// Without a cache, anyone could make the database do that over and over just by reloading the
/// noticeboard. Thirty seconds of staleness is invisible on a leaderboard.
/// </para>
/// <para>
/// The board for one scenario takes the scenario's id from the address, so the number of boards kept is
/// capped too: past <see cref="MaxBoards"/>, new ones are worked out but not kept. Real scenarios are a
/// dozen; a script sending made-up ids can't grow the cache.
/// </para>
/// <para>
/// Two requests arriving together for a board that has just expired may both work it out. That is fine:
/// both get a correct answer, and it can happen at most once per board every thirty seconds per server.
/// </para>
/// </remarks>
public sealed class LeaderboardCache(TimeProvider time)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(30);

    public const int MaxBoards = 64;

    private readonly ConcurrentDictionary<string, (DateTimeOffset Expires, object Board)> _boards = new(StringComparer.Ordinal);

    /// <summary>The board kept under <paramref name="key"/> if it is still fresh, otherwise a new one from <paramref name="load"/>.</summary>
    public async Task<T> GetAsync<T>(string key, Func<Task<T>> load)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(load);
        var now = time.GetUtcNow();
        if (_boards.TryGetValue(key, out var kept) && kept.Expires > now && kept.Board is T board)
        {
            return board;
        }

        var fresh = await load();
        if (_boards.Count < MaxBoards || _boards.ContainsKey(key))
        {
            _boards[key] = (now + Lifetime, fresh);
        }

        return fresh;
    }
}
