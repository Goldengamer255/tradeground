using Microsoft.EntityFrameworkCore;
using Tradeground.Api.Data;
using Tradeground.Contracts;

namespace Tradeground.Api.Accounts;

/// <summary>
/// Public leaderboards. Only display names are shown, never emails. Both are worked out by the database
/// (GROUP BY, ORDER BY, LIMIT), so only the top rows ever leave it, and kept for 30 seconds
/// (<see cref="LeaderboardCache"/>), so reloading the page can't make the database rank everyone again.
/// </summary>
public static class LeaderboardEndpoints
{
    public const int Size = 20;

    /// <summary>Decided (not flat) calls needed to appear on the Up or Down board.</summary>
    public const int MinimumCalls = 20;

    public const int MaxScenarioIdLength = 64;

    public static IEndpointRouteBuilder MapLeaderboardEndpoints(this IEndpointRouteBuilder app)
    {
        var boards = app.MapGroup("/api/leaderboard");
        boards.MapGet("/history", History);
        boards.MapGet("/up-or-down", UpOrDown);
        return app;
    }

    /// <summary>Each player's best Trade Through History return, optionally for one scenario.</summary>
    private static async Task<IResult> History(string? scenario, AppDbContext db, LeaderboardCache cache, CancellationToken cancellationToken)
    {
        if (scenario is { Length: > MaxScenarioIdLength })
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["scenario"] = ["That isn't a scenario."] });
        }

        var only = string.IsNullOrEmpty(scenario) ? null : scenario;
        var board = await cache.GetAsync($"history:{only}", async () =>
        {
            var rows = await HistoryBoard(db, only)
                .OrderByDescending(x => x.Best).ThenByDescending(x => x.Games).ThenBy(x => x.DisplayName)
                .Take(Size)
                .ToListAsync(cancellationToken);

            return new HistoryLeaderboard(
                only,
                rows.Select((x, i) => new HistoryLeader(i + 1, x.DisplayName, Math.Round(x.Best, 2), x.Games)).ToList());
        });

        return Results.Ok(board);
    }

    /// <summary>
    /// The most accurate Up or Down callers with at least <see cref="MinimumCalls"/> decided calls. Accuracy
    /// over many calls means more than a lucky streak: anyone can get five in a row by chance.
    /// </summary>
    private static async Task<IResult> UpOrDown(AppDbContext db, LeaderboardCache cache, CancellationToken cancellationToken)
    {
        var board = await cache.GetAsync("up-or-down", async () =>
        {
            var rows = await UpOrDownBoard(db)
                .OrderByDescending(x => (decimal)x.Right / x.Decided).ThenByDescending(x => x.Decided).ThenBy(x => x.DisplayName)
                .Take(Size)
                .ToListAsync(cancellationToken);

            return new UpOrDownLeaderboard(
                MinimumCalls,
                rows.Select((x, i) => new UpOrDownLeader(i + 1, x.DisplayName, StatsMath.Percent(x.Right, x.Decided), x.Right, x.Decided)).ToList());
        });

        return Results.Ok(board);
    }

    /// <summary>
    /// Every player's best Trade Through History return, one row per player, not yet sorted. Shared by
    /// the leaderboard and the dashboard (which counts the rows ahead of the player), so both rank the same way.
    /// </summary>
    /// <remarks>
    /// Still a query, not a list: nothing runs until it is sorted and cut (leaderboard) or counted
    /// (dashboard), and then PostgreSQL runs it as one statement, roughly
    /// SELECT r.user_id, u.display_name, max((r.final_value - r.starting_cash) * 100 / r.starting_cash), count(*)
    /// FROM history_results r JOIN users u ON r.user_id = u.id WHERE r.starting_cash > 0
    /// GROUP BY r.user_id, u.display_name.
    /// </remarks>
    internal static IQueryable<HistoryBoardRow> HistoryBoard(AppDbContext db, string? scenario = null)
    {
        var games = db.HistoryResults.Where(r => r.StartingCash > 0);
        if (scenario is not null)
        {
            games = games.Where(r => r.ScenarioId == scenario);
        }

        return games
            .Join(db.Users, r => r.UserId, u => u.Id, (r, u) => new { Game = r, u.DisplayName })
            .GroupBy(x => new { x.Game.UserId, x.DisplayName })
            .Select(g => new HistoryBoardRow
            {
                UserId = g.Key.UserId,
                DisplayName = g.Key.DisplayName,
                // Return as a percentage of starting cash. Decimal (PostgreSQL numeric), so it is exact.
                Best = g.Max(x => (decimal)(x.Game.FinalValue - x.Game.StartingCash) * 100m / x.Game.StartingCash),
                Games = g.Count(),
            });
    }

    /// <summary>
    /// Every player with at least <see cref="MinimumCalls"/> decided calls and their right and decided
    /// counts, one row per player, not yet sorted. Shared like <see cref="HistoryBoard"/>.
    /// </summary>
    /// <remarks>
    /// Roughly SELECT c.user_id, u.display_name, count(*) FILTER (WHERE c.correct), count(*)
    /// FROM chart_calls c JOIN users u ON c.user_id = u.id WHERE c.correct IS NOT NULL
    /// GROUP BY c.user_id, u.display_name HAVING count(*) >= 20.
    /// </remarks>
    internal static IQueryable<UpOrDownBoardRow> UpOrDownBoard(AppDbContext db) =>
        db.ChartCalls
            .Where(c => c.Correct != null)
            .Join(db.Users, c => c.UserId, u => u.Id, (c, u) => new { Call = c, u.DisplayName })
            .GroupBy(x => new { x.Call.UserId, x.DisplayName })
            .Select(g => new UpOrDownBoardRow
            {
                UserId = g.Key.UserId,
                DisplayName = g.Key.DisplayName,
                Right = g.Count(x => x.Call.Correct == true),
                Decided = g.Count(),
            })
            .Where(x => x.Decided >= MinimumCalls);
}

// Classes with settable properties rather than records: EF Core can keep building a query on top of
// a projection like this (sort it, filter it, count it), which it can't do through a constructor.

/// <summary>One player's row on the Trade Through History board.</summary>
internal sealed class HistoryBoardRow
{
    public string UserId { get; init; } = "";

    public string DisplayName { get; init; } = "";

    public decimal Best { get; init; }

    public int Games { get; init; }
}

/// <summary>One player's row on the Up or Down board.</summary>
internal sealed class UpOrDownBoardRow
{
    public string UserId { get; init; } = "";

    public string DisplayName { get; init; } = "";

    public int Right { get; init; }

    public int Decided { get; init; }
}
