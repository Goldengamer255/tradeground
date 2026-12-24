using Tradeground.Engine;

namespace Tradeground.Contracts;

// Trade Through History: the shapes of the /api/history API and its live events. Prices are an index
// where trading starts at 100.00, sent as whole cents (10000); money is in cents too. Nothing here
// names the market or its dates until the game is over: that lives only in HistoryResultsView.

public enum HistoryMode
{
    /// <summary>Just you and the market, starting straight away.</summary>
    Solo,

    /// <summary>You against the computer traders, starting straight away.</summary>
    Bots,

    /// <summary>A lobby with a room code; the host starts when everyone is in.</summary>
    Friends,
}

public enum HistoryPhase
{
    Lobby,
    Running,
    Finished,
}

public sealed record HistoryBotView(string Name, string Style);

/// <summary>The choices on the setup screen.</summary>
public sealed record HistoryOptions(
    IReadOnlyList<int> Minutes,
    IReadOnlyList<long> StartingCash,
    IReadOnlyList<HistoryBotView> Bots,
    int MaxPlayers);

/// <summary>Starting money is in cents. <see cref="Name"/> is optional: leave it empty for a made-up one.</summary>
public sealed record CreateHistoryRequest(HistoryMode Mode, int Minutes, long StartingCash, bool Bots, string? Name);

public sealed record JoinHistoryRequest(string? Name);

/// <summary>A seat: the player key goes in X-History-Key; the host key (host only) in X-History-Host-Key.</summary>
public sealed record HistorySeatView(string Code, string PlayerKey, string? HostKey, string Name);

/// <summary>Someone in the room and what they're worth right now.</summary>
public sealed record HistoryStandingView(string Name, bool IsBot, long Value, long ProfitAndLoss);

public sealed record HistoryRankView(int Rank, string Name, bool IsBot, long Cash, long Units, long Value, long ProfitAndLoss);

/// <summary>The answer: which market, when, and what really happened. Only sent once the game is over.</summary>
public sealed record HistoryRevealView(
    string Title,
    string Story,
    string Symbol,
    string Market,
    string Timeframe,
    DateTimeOffset From,
    DateTimeOffset To,
    string StartPrice,
    string EndPrice,
    string Source);

public sealed record HistoryResultsView(
    IReadOnlyList<HistoryRankView> Ranking,
    long EndPrice,
    long BuyAndHoldValue,
    HistoryRevealView Reveal);

/// <summary>
/// The public state of a room. <see cref="Candles"/> holds the warm-up and the candles played so far,
/// never one from the future; <see cref="Results"/> is null until the game is over.
/// </summary>
public sealed record HistoryRoomView(
    string Code,
    HistoryMode Mode,
    HistoryPhase Phase,
    int Minutes,
    long StartingCash,
    int WarmupCandles,
    int PlayCandles,
    int Played,
    IReadOnlyList<CandleView> Candles,
    long Price,
    BookSnapshot Book,
    IReadOnlyList<PublicTrade> RecentTrades,
    IReadOnlyList<HistoryStandingView> Standings,
    long MillisecondsLeft,
    HistoryResultsView? Results);

public sealed record HistoryStopRequest(long Quantity, long StopPrice);

public sealed record HistoryStopView(long StopId, long Quantity, long StopPrice);

public sealed record HistoryStopResponse(HistoryStopView? Stop, string? RejectReason);

public sealed record HistoryActivityView(long Sequence, string Text);

/// <summary>
/// One of the player's own orders trading: <see cref="Candle"/> is the index of the candle it happened
/// on in <see cref="HistoryRoomView.Candles"/> (always one already shown), and <see cref="Price"/> the
/// average price of the order's trades. The chart marks it with a B or an S.
/// </summary>
public sealed record HistoryFillView(long Sequence, int Candle, Side Side, long Quantity, long Price, bool ByStop);

/// <summary>
/// A player's own account. <see cref="MaxBuy"/> is how many units their free cash buys right now;
/// <see cref="FreeUnits"/> is how many they can still sell (owned minus those set aside for orders and stops).
/// <see cref="AverageCost"/> is the average price paid for the units still held (null when holding none).
/// </summary>
public sealed record HistoryMeView(
    string Name,
    bool IsHost,
    long Cash,
    long Units,
    long Value,
    long ProfitAndLoss,
    long FreeCash,
    long FreeUnits,
    long MaxBuy,
    IReadOnlyList<OpenOrderView> Orders,
    IReadOnlyList<HistoryStopView> Stops,
    IReadOnlyList<HistoryActivityView> Activity,
    long? AverageCost,
    IReadOnlyList<HistoryFillView> Fills);

/// <summary>Pushed on every new candle: the candle, the new price, the house's fresh prices and the time left.</summary>
public sealed record HistoryCandleEvent(int Played, CandleView Candle, long Price, BookSnapshot Book, long MillisecondsLeft);
