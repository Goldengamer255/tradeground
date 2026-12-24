namespace Tradeground.Api.Records;

/// <summary>
/// Where finished games are saved for signed-in players. The games only talk to this interface,
/// so they never depend on the database: with no database configured, <see cref="NoGameRecords"/>
/// is used and everything still works for guests.
/// </summary>
/// <remarks>
/// The user id is the signed-in user's ClaimTypes.NameIdentifier claim. Guests have none, and
/// nothing is recorded for them. Money is in cents, never floating point.
/// </remarks>
public interface IGameRecords
{
    Task RecordChartCallAsync(string userId, ChartCallRecord call, CancellationToken cancellationToken = default);

    Task RecordHistoryResultAsync(string userId, HistoryResultRecord result, CancellationToken cancellationToken = default);
}

/// <summary>One Up or Down call. <paramref name="Correct"/> is null when the price ended flat.</summary>
public sealed record ChartCallRecord(
    string Symbol,
    DateTimeOffset MomentNow,
    string Timeframe,
    string Call,
    bool? Correct,
    DateTimeOffset At);

/// <summary>One finished Trade Through History game, from one player's point of view.</summary>
public sealed record HistoryResultRecord(
    string ScenarioId,
    string ScenarioTitle,
    string Mode,
    int Minutes,
    long StartingCash,
    long FinalValue,
    long BuyAndHoldValue,
    int Rank,
    int Players,
    DateTimeOffset FinishedAt);

/// <summary>Used when no database is configured: records nothing.</summary>
public sealed class NoGameRecords : IGameRecords
{
    public Task RecordChartCallAsync(string userId, ChartCallRecord call, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    public Task RecordHistoryResultAsync(string userId, HistoryResultRecord result, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}
