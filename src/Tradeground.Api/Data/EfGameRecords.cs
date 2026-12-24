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
/// </remarks>
public sealed class EfGameRecords(IDbContextFactory<AppDbContext> contexts, ILogger<EfGameRecords> logger) : IGameRecords
{
    public async Task RecordChartCallAsync(string userId, ChartCallRecord call, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(userId);
        ArgumentNullException.ThrowIfNull(call);

        await SaveAsync(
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

        await SaveAsync(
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

    private async Task SaveAsync<T>(T row, CancellationToken cancellationToken)
        where T : class
    {
        try
        {
            await using var db = await contexts.CreateDbContextAsync(cancellationToken);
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
}
