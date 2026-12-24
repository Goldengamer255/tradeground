namespace Tradeground.Contracts;

// Optional accounts: the shapes of /api/account and /api/leaderboard. Accounts only add saved stats
// and leaderboards; every game works the same for guests.

/// <summary>
/// Whether this server has accounts switched on (it needs a database), and who is signed in, if anyone.
/// One request tells the browser app everything it needs to draw the account menu.
/// </summary>
public sealed record AccountStatus(bool Enabled, AccountUser? User);

/// <summary>The signed-in player. The email is only ever shown to its owner.</summary>
public sealed record AccountUser(string DisplayName, string Email, DateTimeOffset CreatedAt);

public sealed record RegisterRequest(string? Email, string? Password, string? DisplayName);

public sealed record LoginRequest(string? Email, string? Password);

/// <summary>Deleting an account asks for the password again, so an unattended signed-in browser isn't enough.</summary>
public sealed record DeleteAccountRequest(string? Password);

/// <summary>Everything saved for a player, for their profile page.</summary>
public sealed record AccountStats(UpOrDownStats UpOrDown, HistoryStats TradeThroughHistory);

/// <summary>
/// Up or Down across every saved call. A flat chart neither breaks nor extends a streak, the same rule
/// as during a run.
/// </summary>
public sealed record UpOrDownStats(
    int Right,
    int Wrong,
    int Flat,
    int CurrentStreak,
    int BestStreak,
    IReadOnlyList<SavedCall> Recent);

/// <summary>One saved call, newest first in lists.</summary>
public sealed record SavedCall(string Symbol, string Timeframe, Direction Call, bool? Correct, DateTimeOffset At);

/// <summary>
/// Trade Through History across every saved game. Percentages are of the starting cash; null when
/// there are no games yet.
/// </summary>
public sealed record HistoryStats(
    int Games,
    decimal? BestReturnPercent,
    decimal? AverageVsBuyAndHoldPercent,
    IReadOnlyList<SavedHistoryResult> Recent);

/// <summary>One saved Trade Through History game. Money is in cents.</summary>
public sealed record SavedHistoryResult(
    string ScenarioId,
    string ScenarioTitle,
    string Mode,
    long StartingCash,
    long FinalValue,
    long BuyAndHoldValue,
    decimal ReturnPercent,
    int Rank,
    int Players,
    DateTimeOffset FinishedAt);

/// <summary>Best return per player, optionally for one scenario only.</summary>
public sealed record HistoryLeaderboard(string? ScenarioId, IReadOnlyList<HistoryLeader> Entries);

public sealed record HistoryLeader(int Rank, string DisplayName, decimal BestReturnPercent, int Games);

/// <summary>
/// Most accurate callers. Only players with at least <see cref="MinimumCalls"/> decided calls are
/// ranked: anyone can be 100% right after three lucky guesses, but not after many.
/// </summary>
public sealed record UpOrDownLeaderboard(int MinimumCalls, IReadOnlyList<UpOrDownLeader> Entries);

public sealed record UpOrDownLeader(int Rank, string DisplayName, decimal AccuracyPercent, int Right, int Decided);
