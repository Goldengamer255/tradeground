namespace Tradeground.Api.Data;

// The database rows behind Records/GameRecords.cs. They mirror ChartCallRecord and HistoryResultRecord,
// plus an Id and the owner's UserId. Kept separate from those records on purpose: the records are what
// the games hand over, these are how the database stores them, and either can change without the other.

/// <summary>One Up or Down call by a signed-in player.</summary>
public sealed class ChartCallEntity
{
    public long Id { get; set; }

    public string UserId { get; set; } = "";

    public string Symbol { get; set; } = "";

    /// <summary>The chart's "now": together with <see cref="Symbol"/> it says which chart it was.</summary>
    public DateTimeOffset MomentNow { get; set; }

    public string Timeframe { get; set; } = "";

    /// <summary>"Up" or "Down".</summary>
    public string Call { get; set; } = "";

    /// <summary>Null when the price ended exactly flat: neither right nor wrong.</summary>
    public bool? Correct { get; set; }

    public DateTimeOffset At { get; set; }
}

/// <summary>One finished Trade Through History game by a signed-in player. Money is in cents.</summary>
public sealed class HistoryResultEntity
{
    public long Id { get; set; }

    public string UserId { get; set; } = "";

    public string ScenarioId { get; set; } = "";

    public string ScenarioTitle { get; set; } = "";

    public string Mode { get; set; } = "";

    public int Minutes { get; set; }

    public long StartingCash { get; set; }

    public long FinalValue { get; set; }

    /// <summary>What the starting cash would be worth had the player bought at the start and held.</summary>
    public long BuyAndHoldValue { get; set; }

    public int Rank { get; set; }

    public int Players { get; set; }

    public DateTimeOffset FinishedAt { get; set; }
}
