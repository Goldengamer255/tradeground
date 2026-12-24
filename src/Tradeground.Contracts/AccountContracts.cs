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

/// <summary>
/// Everything saved for a player, summed up for their dashboard (GET /api/account/dashboard). The
/// database does the counting; only the totals and short lists travel to the browser.
/// </summary>
public sealed record PlayerDashboard(UpOrDownDashboard UpOrDown, HistoryDashboard TradeThroughHistory, LeaderboardStanding Standing);

/// <summary>
/// Up or Down across every saved call. A flat chart is neither right nor wrong, so it doesn't count
/// towards accuracy and neither breaks nor extends a streak (the same rule as during a run).
/// </summary>
/// <param name="AccuracyPercent">Right as a share of decided (right + wrong) calls; null before the first decided call.</param>
/// <param name="CurrentDayStreak">Days in a row (UTC) with at least one call, up to today or yesterday.</param>
/// <param name="ByTimeframe">Every timeframe, shortest first, including ones never played.</param>
/// <param name="ByMarket">Markets played, most played first.</param>
/// <param name="ActivityFrom">The first day of the activity calendar: a Monday about 12 weeks ago.</param>
/// <param name="ActivityTo">The last day of the activity calendar: today (UTC).</param>
/// <param name="Activity">Only days with calls, oldest first. Days missing from the list had none.</param>
/// <param name="Rolling">Accuracy of each block of <paramref name="BlockSize"/> decided calls, oldest first.</param>
public sealed record UpOrDownDashboard(
    int Calls,
    int Right,
    int Wrong,
    int Flat,
    decimal? AccuracyPercent,
    int CurrentStreak,
    int BestStreak,
    int CurrentDayStreak,
    int BestDayStreak,
    IReadOnlyList<AccuracyGroup> ByTimeframe,
    IReadOnlyList<AccuracyGroup> ByMarket,
    DateOnly ActivityFrom,
    DateOnly ActivityTo,
    IReadOnlyList<ActivityDay> Activity,
    int BlockSize,
    IReadOnlyList<AccuracyBlock> Rolling,
    IReadOnlyList<SavedCall> Recent);

/// <summary>Calls for one timeframe ("1h") or one market ("BTC/USDT").</summary>
public sealed record AccuracyGroup(string Key, int Calls, int Right, int Wrong, decimal? AccuracyPercent);

/// <summary>One UTC day with at least one call.</summary>
public sealed record ActivityDay(DateOnly Day, int Calls, int Right);

/// <summary>
/// One block of decided calls, numbered in the order they were made: calls 11 to 20 is the second
/// block of ten. Flat calls are left out, as they are from accuracy.
/// </summary>
public sealed record AccuracyBlock(int FirstCall, int LastCall, int Right, decimal AccuracyPercent);

/// <summary>One saved call, newest first in lists.</summary>
public sealed record SavedCall(string Symbol, string Timeframe, Direction Call, bool? Correct, DateTimeOffset At);

/// <summary>
/// Trade Through History across every saved game. Percentages are of the starting cash; null when
/// there are no games yet.
/// </summary>
/// <param name="BeatBuyAndHold">Games that ended worth more than simply buying at the start and holding.</param>
/// <param name="BestRank">Best finish in a game with other players; null if every game was solo.</param>
/// <param name="Previous">The newest games, newest first (at most a fixed number).</param>
public sealed record HistoryDashboard(
    int Games,
    decimal? BestReturnPercent,
    decimal? AverageReturnPercent,
    int BeatBuyAndHold,
    int? BestRank,
    IReadOnlyList<PreviousGame> Previous);

/// <summary>One saved Trade Through History game. Money is in cents.</summary>
public sealed record PreviousGame(
    string ScenarioId,
    string ScenarioTitle,
    string Mode,
    int Minutes,
    long StartingCash,
    long FinalValue,
    decimal ReturnPercent,
    decimal BuyAndHoldReturnPercent,
    int Rank,
    int Players,
    DateTimeOffset FinishedAt);

/// <summary>
/// Where the player stands on each leaderboard. A rank is null when they aren't on that board yet;
/// <paramref name="UpOrDownCallsNeeded"/> then says how many more decided calls it takes.
/// </summary>
public sealed record LeaderboardStanding(
    int? UpOrDownRank,
    int UpOrDownPlayers,
    int UpOrDownCallsNeeded,
    int? HistoryRank,
    int HistoryPlayers);

/// <summary>Best return per player, optionally for one scenario only.</summary>
public sealed record HistoryLeaderboard(string? ScenarioId, IReadOnlyList<HistoryLeader> Entries);

public sealed record HistoryLeader(int Rank, string DisplayName, decimal BestReturnPercent, int Games);

/// <summary>
/// Most accurate callers. Only players with at least <see cref="MinimumCalls"/> decided calls are
/// ranked: anyone can be 100% right after three lucky guesses, but not after many.
/// </summary>
public sealed record UpOrDownLeaderboard(int MinimumCalls, IReadOnlyList<UpOrDownLeader> Entries);

public sealed record UpOrDownLeader(int Rank, string DisplayName, decimal AccuracyPercent, int Right, int Decided);
