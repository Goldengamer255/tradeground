using Microsoft.EntityFrameworkCore;
using Tradeground.Api.Data;
using Tradeground.Contracts;

namespace Tradeground.Api.Accounts;

/// <summary>
/// Public leaderboards. Only display names are shown, never emails. Both are worked out by the database
/// (GROUP BY, ORDER BY, LIMIT), so only the top rows ever leave it.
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
    private static async Task<IResult> History(string? scenario, AppDbContext db, CancellationToken cancellationToken)
    {
        if (scenario is { Length: > MaxScenarioIdLength })
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["scenario"] = ["That isn't a scenario."] });
        }

        var games = db.HistoryResults.Where(r => r.StartingCash > 0);
        if (!string.IsNullOrEmpty(scenario))
        {
            games = games.Where(r => r.ScenarioId == scenario);
        }

        var rows = await games
            .Join(db.Users, r => r.UserId, u => u.Id, (r, u) => new { Game = r, u.DisplayName })
            .GroupBy(x => new { x.Game.UserId, x.DisplayName })
            .Select(g => new
            {
                g.Key.DisplayName,
                // Return as a percentage of starting cash. Decimal (PostgreSQL numeric), so it is exact.
                Best = g.Max(x => (decimal)(x.Game.FinalValue - x.Game.StartingCash) * 100m / x.Game.StartingCash),
                Games = g.Count(),
            })
            .OrderByDescending(x => x.Best).ThenByDescending(x => x.Games).ThenBy(x => x.DisplayName)
            .Take(Size)
            .ToListAsync(cancellationToken);

        return Results.Ok(new HistoryLeaderboard(
            string.IsNullOrEmpty(scenario) ? null : scenario,
            rows.Select((x, i) => new HistoryLeader(i + 1, x.DisplayName, Math.Round(x.Best, 2), x.Games)).ToList()));
    }

    /// <summary>
    /// The most accurate Up or Down callers with at least <see cref="MinimumCalls"/> decided calls. Accuracy
    /// over many calls means more than a lucky streak: anyone can get five in a row by chance.
    /// </summary>
    private static async Task<IResult> UpOrDown(AppDbContext db, CancellationToken cancellationToken)
    {
        var rows = await db.ChartCalls
            .Where(c => c.Correct != null)
            .Join(db.Users, c => c.UserId, u => u.Id, (c, u) => new { Call = c, u.DisplayName })
            .GroupBy(x => new { x.Call.UserId, x.DisplayName })
            .Select(g => new
            {
                g.Key.DisplayName,
                Right = g.Count(x => x.Call.Correct == true),
                Decided = g.Count(),
            })
            .Where(x => x.Decided >= MinimumCalls)
            .OrderByDescending(x => (decimal)x.Right / x.Decided).ThenByDescending(x => x.Decided).ThenBy(x => x.DisplayName)
            .Take(Size)
            .ToListAsync(cancellationToken);

        return Results.Ok(new UpOrDownLeaderboard(
            MinimumCalls,
            rows.Select((x, i) => new UpOrDownLeader(i + 1, x.DisplayName, StatsMath.Percent(x.Right, x.Decided), x.Right, x.Decided)).ToList()));
    }
}
