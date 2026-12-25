using Microsoft.EntityFrameworkCore;
using Tradeground.Api.Records;

namespace Tradeground.Api.Data;

/// <summary>
/// Saves finished games to PostgreSQL. Registered in place of <see cref="NoGameRecords"/> when a
/// database is configured (see AccountSetup).
/// </summary>
/// <remarks>
/// A singleton that opens a short-lived DbContext per save through IDbContextFactory. A DbContext is
/// not thread-safe and is meant to live for one unit of work, but the games that call this may be
/// singletons themselves (rooms live for the whole app), so they can't be handed a scoped DbContext.
/// <para>
/// Saving is best effort: if the database is unreachable, the error is logged and the game carries on.
/// A player would rather see their result than an error page because their stats couldn't be saved.
/// </para>
/// <para>
/// Each player has a daily allowance of saved games, far beyond what a person plays. Without it, a script
/// signed in to one account could add rows forever: the table, and every dashboard and leaderboard query
/// that reads it, would grow without limit. Past the allowance the game still plays normally; it just
/// isn't added to the stats. Days are UTC days, like the dashboard's.
/// </para>
/// </remarks>
public sealed partial class EfGameRecords(IDbContextFactory<AppDbContext> contexts, ILogger<EfGameRecords> logger) : IGameRecords
{
    /// <summary>
    /// Up or Down calls saved per player per day. Each call takes a few seconds to deal, decide and reveal,
    /// so this is hours of non-stop play.
    /// </summary>
    public const int MaxChartCallsPerDay = 500;

    /// <summary>Trade Through History games saved per player per day. The shortest game is two minutes.</summary>
    public const int MaxHistoryResultsPerDay = 100;

    public async Task RecordChartCallAsync(string userId, ChartCallRecord call, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(userId);
        ArgumentNullException.ThrowIfNull(call);

        var dayStart = StartOfUtcDay(call.At);
        await SaveAsync(
            db => db.ChartCalls.CountAsync(c => c.UserId == userId && c.At >= dayStart, cancellationToken),
            MaxChartCallsPerDay,
            new ChartCallEntity
            {
                UserId = userId,
                Symbol = call.Symbol,
                MomentNow = call.MomentNow.ToUniversalTime(), // PostgreSQL's timestamptz takes UTC only.
                Timeframe = call.Timeframe,
                Call = call.Call,
                Correct = call.Correct,
                At = call.At.ToUniversalTime(),
            },
            cancellationToken);
    }

    public async Task RecordHistoryResultAsync(string userId, HistoryResultRecord result, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(userId);
        ArgumentNullException.ThrowIfNull(result);

        var dayStart = StartOfUtcDay(result.FinishedAt);
        await SaveAsync(
            db => db.HistoryResults.CountAsync(r => r.UserId == userId && r.FinishedAt >= dayStart, cancellationToken),
            MaxHistoryResultsPerDay,
            new HistoryResultEntity
            {
                UserId = userId,
                ScenarioId = result.ScenarioId,
                ScenarioTitle = result.ScenarioTitle,
                Mode = result.Mode,
                Minutes = result.Minutes,
                StartingCash = result.StartingCash,
                FinalValue = result.FinalValue,
                BuyAndHoldValue = result.BuyAndHoldValue,
                Rank = result.Rank,
                Players = result.Players,
                FinishedAt = result.FinishedAt.ToUniversalTime(),
            },
            cancellationToken);
    }

    /// <summary>Midnight UTC on the day of <paramref name="at"/>, as PostgreSQL's timestamptz wants it.</summary>
    private static DateTimeOffset StartOfUtcDay(DateTimeOffset at) => new(at.UtcDateTime.Date, TimeSpan.Zero);

    /// <param name="savedToday">Counts the player's rows already saved today, through the (user_id, time) index.</param>
    /// <param name="dailyLimit">No more rows are saved once today's count reaches this.</param>
    private async Task SaveAsync<T>(Func<AppDbContext, Task<int>> savedToday, int dailyLimit, T row, CancellationToken cancellationToken)
        where T : class
    {
        try
        {
            await using var db = await contexts.CreateDbContextAsync(cancellationToken);

            // Counted, then saved: two requests at the same instant could both pass at 499 and save 501.
            // Harmless; the point is to stop unlimited growth, not to count exactly.
            if (await savedToday(db) >= dailyLimit)
            {
                LogDailyLimit(logger, typeof(T).Name);
                return;
            }

            db.Add(row);
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Any failure, not just database errors: with retries on, EF reports a lasting outage as
            // RetryLimitExceededException, and a failed managed-identity token comes from Azure.Identity.
            // Saving is best effort, so none of them may turn a finished game into an error page.
            // Also covers a user deleted a moment ago (the foreign key refuses the row): nothing to keep.
            logger.LogWarning(e, "Couldn't save a {Kind} for a signed-in player; the game carries on.", typeof(T).Name);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "A player reached today's limit of saved {Kind} rows; this one wasn't saved.")]
    private static partial void LogDailyLimit(ILogger logger, string kind);
}
