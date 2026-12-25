using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Tradeground.Api.Data;
using Tradeground.Contracts;
using Timeframe = Tradeground.Game.Charts.Timeframe;

namespace Tradeground.Api.Accounts;

/// <summary>
/// GET /api/account/dashboard: everything saved for the signed-in player, summed up for their dashboard.
/// </summary>
/// <remarks>
/// The database does the counting. Each LINQ query below becomes one SQL statement (the comment above
/// each shows roughly which), filtered by user_id first, so PostgreSQL reads only this player's rows
/// through the (user_id, at) and (user_id, finished_at) indexes. At most eleven small statements, the
/// same number whether the player has made ten calls or ten thousand: never one query per call or game.
/// <para>
/// One DbContext runs one query at a time, so the queries run one after another. Each is quick
/// (one player's rows, through an index), so that is simpler than juggling several contexts.
/// </para>
/// </remarks>
public static class DashboardEndpoint
{
    public const int RecentCalls = 20;

    /// <summary>How many previous Trade Through History games are listed. The stats count every game.</summary>
    public const int PreviousGames = 30;

    /// <summary>How wide the activity calendar is.</summary>
    public const int CalendarWeeks = 12;

    /// <summary>Decided calls per point on the rolling accuracy line.</summary>
    public const int BlockSize = 10;

    /// <summary>The most recent blocks shown, so a long history still fits on one chart.</summary>
    public const int MaxBlocks = 40;

    /// <summary>
    /// The most calls read one by one, for the streaks. Twenty days of the most a player can save
    /// (EfGameRecords.MaxChartCallsPerDay), so for a person it is everything they ever played. The totals
    /// are counted by the database and always cover every call.
    /// </summary>
    public const int MaxCallsForStreaks = 10_000;

    public static async Task<IResult> Get(
        ClaimsPrincipal principal,
        UserManager<AppUser> users,
        AppDbContext db,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        // The display name is needed for the leaderboard tie-break, so load the user, not just the id.
        // A valid cookie for an account deleted in another browser finds nobody: answer 401.
        if (await users.GetUserAsync(principal) is not { } user)
        {
            return Results.Unauthorized();
        }

        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        var upOrDown = await LoadUpOrDownAsync(db, user.Id, today, cancellationToken);
        var (history, historyBest) = await LoadHistoryAsync(db, user.Id, cancellationToken);
        var standing = await LoadStandingAsync(db, user, upOrDown, history, historyBest, cancellationToken);
        return Results.Ok(new PlayerDashboard(upOrDown, history, standing));
    }

    private static async Task<UpOrDownDashboard> LoadUpOrDownAsync(AppDbContext db, string userId, DateOnly today, CancellationToken cancellationToken)
    {
        var calls = db.ChartCalls.Where(c => c.UserId == userId);

        // Streaks and the rolling line depend on order, which GROUP BY throws away, so these read each
        // call's outcome in time order. One nullable boolean per call, and at most the latest 10,000, so a
        // dashboard costs the same however long someone has played (the newest are read, then put back
        // into time order here).
        //   SELECT c.correct FROM chart_calls c WHERE c.user_id = @userId ORDER BY c.at DESC, c.id DESC LIMIT 10000
        var outcomes = await calls
            .OrderByDescending(c => c.At).ThenByDescending(c => c.Id)
            .Take(MaxCallsForStreaks)
            .Select(c => c.Correct)
            .ToListAsync(cancellationToken);
        outcomes.Reverse();

        // Grouped by market and timeframe together: at most 4 markets x 5 timeframes = 20 rows, which
        // are then added up per timeframe, per market and overall here. One query instead of three.
        //   SELECT c.symbol, c.timeframe, count(*),
        //          count(*) FILTER (WHERE c.correct), count(*) FILTER (WHERE NOT c.correct)
        //   FROM chart_calls c WHERE c.user_id = @userId GROUP BY c.symbol, c.timeframe
        var groups = await calls
            .GroupBy(c => new { c.Symbol, c.Timeframe })
            .Select(g => new
            {
                g.Key.Symbol,
                g.Key.Timeframe,
                Calls = g.Count(),
                Right = g.Count(c => c.Correct == true),
                Wrong = g.Count(c => c.Correct == false),
            })
            .ToListAsync(cancellationToken);

        // One row per day played, over all time (the best day streak needs every day; the calendar
        // shows the last 12 weeks of them). Days are UTC days, the same for every player.
        //   SELECT (c.at AT TIME ZONE 'UTC')::date AS day, count(*), count(*) FILTER (WHERE c.correct)
        //   FROM chart_calls c WHERE c.user_id = @userId GROUP BY day ORDER BY day
        var days = await calls
            .GroupBy(c => DateOnly.FromDateTime(c.At.UtcDateTime))
            .Select(g => new { Day = g.Key, Calls = g.Count(), Right = g.Count(c => c.Correct == true) })
            .OrderBy(d => d.Day)
            .ToListAsync(cancellationToken);

        //   SELECT ... FROM chart_calls c WHERE c.user_id = @userId ORDER BY c.at DESC, c.id DESC LIMIT 20
        var recent = await calls
            .OrderByDescending(c => c.At).ThenByDescending(c => c.Id)
            .Take(RecentCalls)
            .Select(c => new { c.Symbol, c.Timeframe, c.Call, c.Correct, c.At })
            .ToListAsync(cancellationToken);

        var (current, best) = StatsMath.Streaks(outcomes);
        var (currentDays, bestDays) = StatsMath.DayStreaks(days.Select(d => d.Day), today);
        var rolling = StatsMath.RollingAccuracy(outcomes, BlockSize);
        var calendarStart = StatsMath.CalendarStart(today, CalendarWeeks);

        int right = groups.Sum(g => g.Right), wrong = groups.Sum(g => g.Wrong), total = groups.Sum(g => g.Calls);

        // Every timeframe, in the game's order, even ones never played: an empty bar says "try this one".
        var byTimeframe = Timeframe.Intraday
            .Select(t => Group(t.Id, groups.Where(g => g.Timeframe == t.Id).Select(g => (g.Calls, g.Right, g.Wrong))))
            .ToList();
        var byMarket = groups
            .GroupBy(g => g.Symbol)
            .Select(m => Group(m.Key, m.Select(g => (g.Calls, g.Right, g.Wrong))))
            .OrderByDescending(m => m.Calls).ThenBy(m => m.Key, StringComparer.Ordinal)
            .ToList();

        return new UpOrDownDashboard(
            total,
            right,
            wrong,
            total - right - wrong,
            right + wrong == 0 ? null : StatsMath.Percent(right, right + wrong),
            current,
            best,
            currentDays,
            bestDays,
            byTimeframe,
            byMarket,
            calendarStart,
            today,
            days.Where(d => d.Day >= calendarStart).Select(d => new ActivityDay(d.Day, d.Calls, d.Right)).ToList(),
            BlockSize,
            rolling.TakeLast(MaxBlocks).ToList(),
            recent.Select(c => new SavedCall(
                c.Symbol, c.Timeframe, c.Call == nameof(Direction.Down) ? Direction.Down : Direction.Up, c.Correct, c.At)).ToList());
    }

    private static AccuracyGroup Group(string key, IEnumerable<(int Calls, int Right, int Wrong)> rows)
    {
        var list = rows.ToList();
        int calls = list.Sum(r => r.Calls), right = list.Sum(r => r.Right), wrong = list.Sum(r => r.Wrong);
        return new AccuracyGroup(key, calls, right, wrong, right + wrong == 0 ? null : StatsMath.Percent(right, right + wrong));
    }

    /// <returns>The dashboard section, plus the unrounded best return, which the leaderboard rank compares against.</returns>
    private static async Task<(HistoryDashboard Dashboard, decimal? Best)> LoadHistoryAsync(AppDbContext db, string userId, CancellationToken cancellationToken)
    {
        // Games with no starting cash can't have a return (and the leaderboard skips them too).
        var games = db.HistoryResults.Where(r => r.UserId == userId && r.StartingCash > 0);

        // Every total in one statement. Grouping by user_id (one player, so one group) is how LINQ asks
        // for several aggregates at once; with no games there is no group, and no row comes back.
        //   SELECT count(*), max((final_value - starting_cash) * 100 / starting_cash),
        //          avg((final_value - starting_cash) * 100 / starting_cash),
        //          count(*) FILTER (WHERE final_value > buy_and_hold_value),
        //          min(CASE WHEN players > 1 THEN rank END)
        //   FROM history_results WHERE user_id = @userId AND starting_cash > 0 GROUP BY user_id
        var summary = await games
            .GroupBy(r => r.UserId)
            .Select(g => new
            {
                Games = g.Count(),
                Best = g.Max(r => (decimal)(r.FinalValue - r.StartingCash) * 100m / r.StartingCash),
                Average = g.Average(r => (decimal)(r.FinalValue - r.StartingCash) * 100m / r.StartingCash),
                Beat = g.Count(r => r.FinalValue > r.BuyAndHoldValue),

                // Coming first in a solo game says nothing, so only games with other players count.
                BestRank = g.Min(r => r.Players > 1 ? (int?)r.Rank : null),
            })
            .SingleOrDefaultAsync(cancellationToken);

        //   SELECT ... FROM history_results WHERE user_id = @userId AND starting_cash > 0
        //   ORDER BY finished_at DESC, id DESC LIMIT 30
        var previous = await games
            .AsNoTracking() // Read only: whole entities, so skip change tracking.
            .OrderByDescending(r => r.FinishedAt).ThenByDescending(r => r.Id)
            .Take(PreviousGames)
            .ToListAsync(cancellationToken);

        var dashboard = new HistoryDashboard(
            summary?.Games ?? 0,
            summary is null ? null : Math.Round(summary.Best, 2),
            summary is null ? null : Math.Round(summary.Average, 2),
            summary?.Beat ?? 0,
            summary?.BestRank,
            previous.Select(r => new PreviousGame(
                r.ScenarioId,
                r.ScenarioTitle,
                r.Mode,
                r.Minutes,
                r.StartingCash,
                r.FinalValue,
                // Worked out here from whole cents, so they are exact (see StatsMath.Percent).
                StatsMath.Percent(r.FinalValue - r.StartingCash, r.StartingCash),
                StatsMath.Percent(r.BuyAndHoldValue - r.StartingCash, r.StartingCash),
                r.Rank,
                r.Players,
                r.FinishedAt)).ToList());
        return (dashboard, summary?.Best);
    }

    /// <summary>
    /// The player's place on each leaderboard: 1 + the number of players ahead of them in the board's own
    /// order. Counting is much cheaper than sorting every player to find one position.
    /// </summary>
    private static async Task<LeaderboardStanding> LoadStandingAsync(
        AppDbContext db,
        AppUser user,
        UpOrDownDashboard upOrDown,
        HistoryDashboard history,
        decimal? historyBest,
        CancellationToken cancellationToken)
    {
        var name = user.DisplayName;
        var minimum = LeaderboardEndpoints.MinimumCalls;
        long myRight = upOrDown.Right, myDecided = upOrDown.Right + upOrDown.Wrong;

        int? upOrDownRank = null;
        var upOrDownPlayers = 0;
        if (myDecided >= minimum)
        {
            var board = LeaderboardEndpoints.UpOrDownBoard(db);

            // Counts the board's rows that are ahead of this player. The condition is on per-player totals,
            // so EF Core puts it in the board's HAVING clause:
            //   SELECT count(*) FROM (SELECT 1 FROM chart_calls c JOIN users u ... GROUP BY c.user_id, u.display_name
            //                         HAVING count(*) >= 20 AND (right * @myDecided > @myRight * decided OR ...))
            // "Ahead" is the board's order: higher
            // accuracy, then more decided calls, then display name A to Z. Accuracies are compared by
            // cross-multiplying (a/b > c/d exactly when a*d > c*b, for positive b and d), so no
            // division and no rounding: two players on 3 of 4 and 15 of 20 really are tied.
            var ahead = await board.CountAsync(
                x => x.Right * myDecided > myRight * x.Decided
                     || (x.Right * myDecided == myRight * x.Decided
                         && (x.Decided > myDecided || (x.Decided == myDecided && string.Compare(x.DisplayName, name) < 0))),
                cancellationToken);
            upOrDownRank = ahead + 1;
            upOrDownPlayers = await board.CountAsync(cancellationToken);
        }

        int? historyRank = null;
        var historyPlayers = 0;
        if (historyBest is { } best)
        {
            var board = LeaderboardEndpoints.HistoryBoard(db);

            // The same idea: best return higher, then more games, then display name. "best" came out of
            // PostgreSQL unrounded, so it compares equal to this player's own row.
            var ahead = await board.CountAsync(
                x => x.Best > best
                     || (x.Best == best
                         && (x.Games > history.Games || (x.Games == history.Games && string.Compare(x.DisplayName, name) < 0))),
                cancellationToken);
            historyRank = ahead + 1;
            historyPlayers = await board.CountAsync(cancellationToken);
        }

        return new LeaderboardStanding(
            upOrDownRank,
            upOrDownPlayers,
            (int)Math.Max(0, minimum - myDecided),
            historyRank,
            historyPlayers);
    }
}
