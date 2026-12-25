using System.Globalization;
using Tradeground.Engine;
using Tradeground.Game.Charts;

namespace Tradeground.Game.History;

public enum HistoryPhase
{
    /// <summary>Friends are joining; nothing trades yet.</summary>
    Lobby,

    /// <summary>Candles are being played and everyone can trade.</summary>
    Running,

    /// <summary>The last candle has been played; results and the market are revealed.</summary>
    Finished,
}

/// <summary>A seat at the table: a person (with a user id if they are signed in) or a computer trader.</summary>
public sealed record HistorySeat(string TraderId, string Name, bool IsBot, string? UserId);

/// <summary>A stop-loss: if a candle closes at or below <see cref="StopPrice"/>, sell <see cref="Quantity"/> at the market.</summary>
public sealed record StopOrder(long Id, string TraderId, long Quantity, long StopPrice);

/// <summary>Something that happened to a player while they weren't clicking: a resting order filled, a stop fired.</summary>
public sealed record Activity(long Sequence, string Text);

public sealed record StopResult(StopOrder? Stop, string? RejectReason);

/// <summary>
/// One of a player's orders trading: which side, how many, at what average price, and on which candle
/// (an index into <see cref="HistoryRoom.Revealed"/>). The chart marks these with B and S, so players
/// can see where they bought and sold. <see cref="ByStop"/> is true when a stop-loss sold for them.
/// </summary>
public sealed record Fill(long Sequence, int CandleIndex, Side Side, long Quantity, long AveragePrice, bool ByStop);

/// <summary>One player's money, as they see it. Value and profit use the latest close.</summary>
public sealed record HistoryAccount(
    HistorySeat Seat,
    long Cash,
    long Units,
    long ReservedCash,
    long ReservedUnits,
    long Value,
    long MaxBuy,
    IReadOnlyList<Order> Orders,
    IReadOnlyList<StopOrder> Stops,
    IReadOnlyList<Activity> Activity,
    IReadOnlyList<Fill> Fills,
    long? AverageCost);

public sealed record HistoryStanding(HistorySeat Seat, long Cash, long Units, long Value);

public sealed record HistoryRank(int Rank, HistorySeat Seat, long Cash, long Units, long Value, long ProfitAndLoss);

/// <summary>
/// The end of a game. The buy-and-hold benchmark puts the starting money into whole units at 100.00
/// and holds them to the end: what "just buying and waiting" would have earned, before any trading costs.
/// </summary>
public sealed record HistoryResult(IReadOnlyList<HistoryRank> Ranking, long EndPrice, long BuyAndHoldValue, HistoryScenario Scenario);

/// <summary>What one new candle did: the candle, every trade it caused, and whether the game just ended.</summary>
public sealed record CandleStep(Candle Candle, int Played, IReadOnlyList<Trade> Trades, bool Finished);

/// <summary>
/// One game of Trade Through History: a real market replayed candle by candle through a real order book.
/// </summary>
/// <remarks>
/// <para>
/// Not thread-safe, like GameRoom: the API gives each room one worker. No clock either: the API's
/// ticker calls <see cref="Advance"/>, so tests can play a whole game in microseconds.
/// </para>
/// <para>
/// Liquidity comes from "the house", a market maker that posts a ladder of buy and sell orders around
/// each new close. It has no cash limit, but it trades through the same ledger as everyone else, so the
/// totals of cash and units across all accounts never change: every unit a player owns, the house sold.
/// </para>
/// <para>
/// Long-only: players can buy and then sell what they own, but never sell what they don't have. Every
/// order is checked against the worst case (all of a player's open orders filling) before it reaches
/// the book, so cash and units can never go negative.
/// </para>
/// </remarks>
public sealed class HistoryRoom
{
    public const string HouseId = "house";

    /// <summary>The house posts this many prices on each side.</summary>
    public const int HouseLevels = 10;

    /// <summary>The nearest house prices sit 0.05% from the close; each further level is 0.07% beyond.</summary>
    public const long FirstLevelBasisPoints = 5;

    public const long LevelStepBasisPoints = 7;

    /// <summary>At least 25,000 credits (in cents) at every house price, so big orders feel slippage but small ones don't.</summary>
    public const long MinLevelNotional = 2_500_000;

    /// <summary>
    /// The most units one order or stop-loss can be for. The book refuses anything bigger anyway, but
    /// the risk checks multiply quantity by price BEFORE the book sees the order, so the cap has to be
    /// checked first: a quantity of 9,000,000,000,000,000,000 would otherwise overflow that sum and crash
    /// the request instead of getting a polite "no".
    /// </summary>
    public const long MaxOrderQuantity = 1_000_000_000;

    /// <summary>
    /// A limit price can be at most this many times the current price. Nobody needs a price 1,000 times
    /// the market, and the cap keeps every price x quantity sum far below the largest number a long can
    /// hold (1,000 x a few hundred thousand cents x a billion units still fits with room to spare).
    /// </summary>
    public const long MaxPriceMultiple = 1_000;

    /// <summary>
    /// How many resting limit orders and stop-losses one person can have waiting at once. Every risk check
    /// looks through a player's waiting orders, so without a cap someone could post thousands of tiny
    /// orders and make every request in the room slow. 50 is far more than anyone uses in a real game.
    /// </summary>
    public const int MaxWaitingOrders = 50;

    private const int ActivityKept = 20;

    /// <summary>Plenty for one game's chart marks, and it stops one player growing the room's memory without limit.</summary>
    private const int FillsKept = 400;

    private readonly HistoryScenario _scenario;
    private readonly IReadOnlyList<Candle> _candles;
    private readonly OrderBook _book;
    private readonly Ledger _ledger;
    private readonly Dictionary<string, HistorySeat> _seats = [];
    private readonly Dictionary<string, ComputerTrader> _bots = [];
    private readonly Dictionary<long, OpenOrder> _openOrders = [];
    private readonly List<StopOrder> _stops = [];
    private readonly Dictionary<string, List<Activity>> _activity = [];
    private readonly List<Trade> _tape = [];
    private readonly Dictionary<string, List<Fill>> _fills = [];
    private readonly Dictionary<string, CostBasis> _costs = [];
    private long _nextStopId = 1;
    private long _nextActivity = 1;
    private long _nextFill = 1;

    public HistoryRoom(HistoryScenario scenario, long startingCash)
    {
        ArgumentNullException.ThrowIfNull(scenario);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(startingCash);
        _scenario = scenario;
        _candles = scenario.Candles.Select(c => PriceIndex.Rebase(c, scenario.StartPrice)).ToList();
        if (_candles.Any(c => !c.IsValid))
        {
            throw new ArgumentException($"Scenario {scenario.Id} has a price too small to show after rebasing.", nameof(scenario));
        }

        StartingCash = startingCash;
        _book = new OrderBook("HIST", MaxOrderQuantity);
        _ledger = new Ledger(startingCash);
        _ledger.Open(HouseId);
    }

    public HistoryPhase Phase { get; private set; } = HistoryPhase.Lobby;

    public long StartingCash { get; }

    public int WarmupCandles => _scenario.WarmupCandles;

    public int PlayCandles => _scenario.PlayCandles;

    /// <summary>How many play candles have been revealed.</summary>
    public int Played { get; private set; }

    /// <summary>The warm-up plus every candle played so far, rebased. Never a candle from the future.</summary>
    public IReadOnlyList<Candle> Revealed => _candles.Take(WarmupCandles + Played).ToList();

    /// <summary>The latest close: 100.00 until the first play candle.</summary>
    public long Price => _candles[WarmupCandles + Played - 1].Close;

    /// <summary>The highest limit price allowed right now: <see cref="MaxPriceMultiple"/> times the latest close.</summary>
    public long MaxLimitPrice => Price * MaxPriceMultiple;

    public IReadOnlyCollection<HistorySeat> Seats => _seats.Values;

    public IEnumerable<HistorySeat> People => _seats.Values.Where(s => !s.IsBot);

    public Ledger Ledger => _ledger;

    public IReadOnlyList<Trade> Tape => _tape;

    public HistoryResult? Result { get; private set; }

    /// <summary>The scenario, which only the API's results mapping may show (and only once finished).</summary>
    public HistoryScenario Scenario => _scenario;

    /// <summary>The time span the scenario's candles cover, for the reveal.</summary>
    public string Timeframe => _scenario.Timeframe;

    public BookSnapshot Snapshot(int depth = HouseLevels) => _book.GetSnapshot(depth);

    public bool IsPerson(string traderId) => _seats.TryGetValue(traderId, out var seat) && !seat.IsBot;

    public HistorySeat GetSeat(string traderId) => _seats[traderId];

    public bool IsNameTaken(string name) =>
        _seats.Values.Any(s => string.Equals(s.Name, name.Trim(), StringComparison.OrdinalIgnoreCase)) ||
        ComputerTrader.Roster.Any(b => string.Equals(b.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

    public HistorySeat Join(string traderId, string name, string? userId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(traderId);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (Phase != HistoryPhase.Lobby)
        {
            throw new InvalidOperationException("The game has already started.");
        }

        // Names are how players find themselves in the standings, so they must be unique.
        if (IsNameTaken(name))
        {
            throw new InvalidOperationException($"The name {name.Trim()} is already taken in this room.");
        }

        return AddSeat(new HistorySeat(traderId, name.Trim(), IsBot: false, userId));
    }

    /// <summary>Seats the computer traders. Their ids can't clash with people's, which are random 32-character keys.</summary>
    public void AddBots()
    {
        if (Phase != HistoryPhase.Lobby)
        {
            throw new InvalidOperationException("Computer traders join before the game starts.");
        }

        foreach (var profile in ComputerTrader.Roster)
        {
            var id = $"bot:{profile.Kind}";
            if (!_seats.ContainsKey(id))
            {
                _bots[id] = ComputerTrader.Create(profile.Kind);
                AddSeat(new HistorySeat(id, profile.Name, IsBot: true, UserId: null));
            }
        }
    }

    /// <summary>Opens trading at 100.00: the house posts its first prices and the computer traders make their first moves.</summary>
    public IReadOnlyList<Trade> Start()
    {
        if (Phase != HistoryPhase.Lobby)
        {
            throw new InvalidOperationException("The game has already started.");
        }

        if (!People.Any())
        {
            throw new InvalidOperationException("A game needs at least one player.");
        }

        Phase = HistoryPhase.Running;
        var before = _tape.Count;
        QuoteHouse();
        RunBots();
        return _tape.Skip(before).ToList();
    }

    /// <summary>
    /// Plays the next candle. In order: the house moves its prices to the new close (which can fill
    /// resting orders it now crosses, at their own prices), stop-losses at or above the close fire as
    /// market sells, then the computer traders act. After the last candle the game ends.
    /// </summary>
    public CandleStep Advance()
    {
        if (Phase != HistoryPhase.Running)
        {
            throw new InvalidOperationException("The game isn't running.");
        }

        var before = _tape.Count;
        Played++;
        var candle = _candles[WarmupCandles + Played - 1];

        QuoteHouse();
        TriggerStops(candle.Close);
        RunBots();

        var trades = _tape.Skip(before).ToList();
        if (Played == PlayCandles)
        {
            Finish();
        }

        return new CandleStep(candle, Played, trades, Phase == HistoryPhase.Finished);
    }

    /// <summary>A player's buy or sell. Risk checks first: nothing unaffordable ever reaches the book.</summary>
    public OrderResult Submit(OrderRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Phase != HistoryPhase.Running)
        {
            return OrderResult.Rejected(0, Phase == HistoryPhase.Lobby ? "The game hasn't started yet." : "The game is over.");
        }

        if (!_seats.ContainsKey(request.TraderId))
        {
            return OrderResult.Rejected(0, "Unknown player.");
        }

        // A number that isn't Buy/Sell or Limit/Market (JSON accepts any integer for an enum) would
        // otherwise slip past the checks below, which only look for the values they know.
        if (!Enum.IsDefined(request.Side) || !Enum.IsDefined(request.Type))
        {
            return OrderResult.Rejected(0, "Choose buy or sell, and market or limit.");
        }

        if (request.Quantity <= 0)
        {
            return OrderResult.Rejected(0, "Choose a quantity of at least 1.");
        }

        // Size and price limits come BEFORE the risk check, because the risk check multiplies them.
        if (request.Quantity > MaxOrderQuantity)
        {
            return OrderResult.Rejected(0, QuantityTooBig());
        }

        if (request.Type == OrderType.Limit && request.LimitPrice is null or <= 0)
        {
            return OrderResult.Rejected(0, "A limit order needs a price above zero.");
        }

        // Sells too: a sell at an absurd price would sit on the book, and the next player's market buy
        // would have to add it into their cost.
        if (request.Type == OrderType.Limit && request.LimitPrice > MaxLimitPrice)
        {
            return OrderResult.Rejected(
                0,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"That price is too far from the market. A limit price can be at most {MaxPriceMultiple:N0} times the current price, so {PriceIndex.Format(MaxLimitPrice)} right now."));
        }

        if (request.Type == OrderType.Limit && WaitingOrders(request.TraderId) >= MaxWaitingOrders)
        {
            return OrderResult.Rejected(0, TooManyWaiting());
        }

        if (CheckRisk(request) is { } rejection)
        {
            return OrderResult.Rejected(0, rejection);
        }

        return Execute(request);
    }

    public bool Cancel(string traderId, long orderId)
    {
        if (Phase != HistoryPhase.Running || traderId == HouseId || !_book.Cancel(orderId, traderId))
        {
            return false;
        }

        _openOrders.Remove(orderId);
        return true;
    }

    /// <summary>
    /// Adds a stop-loss. Its units are set aside like a sell order's, so a stop can always be honoured:
    /// you can't sell the same units twice.
    /// </summary>
    public StopResult AddStop(string traderId, long quantity, long stopPrice)
    {
        if (Phase != HistoryPhase.Running)
        {
            return new StopResult(null, Phase == HistoryPhase.Lobby ? "The game hasn't started yet." : "The game is over.");
        }

        if (!IsPerson(traderId))
        {
            return new StopResult(null, "Unknown player.");
        }

        if (quantity <= 0)
        {
            return new StopResult(null, "Choose a quantity of at least 1.");
        }

        if (quantity > MaxOrderQuantity)
        {
            return new StopResult(null, QuantityTooBig());
        }

        if (WaitingOrders(traderId) >= MaxWaitingOrders)
        {
            return new StopResult(null, TooManyWaiting());
        }

        if (stopPrice <= 0 || stopPrice >= Price)
        {
            return new StopResult(null, $"A stop-loss sells if the price falls to it, so it must be below the current price ({PriceIndex.Format(Price)}).");
        }

        if (UnitsRejection(traderId, quantity, "protect") is { } rejection)
        {
            return new StopResult(null, rejection);
        }

        var stop = new StopOrder(_nextStopId++, traderId, quantity, stopPrice);
        _stops.Add(stop);
        return new StopResult(stop, null);
    }

    public bool CancelStop(string traderId, long stopId) =>
        Phase == HistoryPhase.Running && _stops.RemoveAll(s => s.Id == stopId && s.TraderId == traderId) > 0;

    public HistoryAccount Account(string traderId)
    {
        var seat = _seats[traderId];
        var account = _ledger.Get(traderId);
        var orders = _openOrders
            .Where(kv => kv.Value.TraderId == traderId)
            .Select(kv => _book.FindOrder(kv.Key) is { } order && order.Remaining == kv.Value.Remaining
                ? order
                : throw new InvalidOperationException($"Risk tracking is out of sync with the book for order {kv.Key}."))
            .OrderBy(o => o.Sequence)
            .ToList();

        return new HistoryAccount(
            seat,
            account.Cash,
            account.Position,
            ReservedCash(traderId),
            ReservedUnits(traderId),
            ValueOf(account, Price),
            Phase == HistoryPhase.Running ? AffordableBuy(traderId) : 0,
            orders,
            _stops.Where(s => s.TraderId == traderId).ToList(),
            _activity.TryGetValue(traderId, out var log) ? log.ToList() : [],
            _fills.TryGetValue(traderId, out var fills) ? fills.ToList() : [],
            _costs.GetValueOrDefault(traderId).AveragePrice);
    }

    /// <summary>
    /// Everyone's value right now, best first. Shown live so players can see how the bots are doing.
    /// On a tie (everyone, in the lobby) people come before computer traders.
    /// </summary>
    public IReadOnlyList<HistoryStanding> Standings() =>
        _seats.Values
            .Select(seat =>
            {
                var account = _ledger.Get(seat.TraderId);
                return new HistoryStanding(seat, account.Cash, account.Position, ValueOf(account, Price));
            })
            .OrderByDescending(s => s.Value)
            .ThenBy(s => s.Seat.IsBot)
            .ThenBy(s => s.Seat.Name, StringComparer.Ordinal)
            .ToList();

    /// <summary>Total units the player could buy right now with their free cash, walking up the sellers' prices.</summary>
    public long AffordableBuy(string traderId)
    {
        var free = _ledger.Get(traderId).Cash - ReservedCash(traderId);
        long units = 0;
        foreach (var (price, quantity) in OthersAsks(traderId))
        {
            var affordable = Math.Min(quantity, free / price);
            units += affordable;
            free -= affordable * price;
            if (affordable < quantity)
            {
                break;
            }
        }

        return units;
    }

    /// <summary>
    /// The house cancels its old prices and posts a fresh ladder around the latest close. Prices are
    /// in basis points of the close, so the ladder looks the same whether the index is at 40 or 400.
    /// </summary>
    private void QuoteHouse()
    {
        foreach (var orderId in _openOrders.Where(kv => kv.Value.TraderId == HouseId).Select(kv => kv.Key).ToList())
        {
            _book.Cancel(orderId, HouseId);
            _openOrders.Remove(orderId);
        }

        var close = Price;
        var notional = Math.Max(MinLevelNotional, StartingCash / 4);
        for (var level = 0; level < HouseLevels; level++)
        {
            var offset = Math.Max(1, close * (FirstLevelBasisPoints + (level * LevelStepBasisPoints)) / 10_000);
            var bid = close - offset;
            var ask = close + offset;
            if (bid > 0)
            {
                Execute(OrderRequest.Limit(HouseId, Side.Buy, bid, Math.Max(1, notional / bid)));
            }

            Execute(OrderRequest.Limit(HouseId, Side.Sell, ask, Math.Max(1, notional / ask)));
        }
    }

    private void TriggerStops(long close)
    {
        var triggered = _stops.Where(s => close <= s.StopPrice).ToList();
        foreach (var stop in triggered)
        {
            // Removed first, which releases its units so the market sell below passes the risk check.
            _stops.Remove(stop);
            var result = Execute(OrderRequest.Market(stop.TraderId, Side.Sell, stop.Quantity), byStop: true);
            var sold = result.FilledQuantity;
            var text = sold == 0
                ? $"Stop-loss at {PriceIndex.Format(stop.StopPrice)} triggered, but there were no buyers, so nothing was sold."
                : $"Stop-loss at {PriceIndex.Format(stop.StopPrice)} triggered: sold {sold} at an average of {PriceIndex.Format(AveragePrice(result.Trades))}" +
                  (sold < stop.Quantity ? $". There were no more buyers, so {stop.Quantity - sold} were not sold." : ".");
            Log(stop.TraderId, text);
        }
    }

    private void RunBots()
    {
        var closes = Revealed.Select(c => c.Close).ToList();
        foreach (var (id, bot) in _bots)
        {
            var account = _ledger.Get(id);
            switch (bot.Decide(closes, holding: account.Position > 0))
            {
                case BotMove.BuyAll when AffordableBuy(id) is > 0 and var units:
                    var bought = Submit(OrderRequest.Market(id, Side.Buy, units));
                    if (bought.FilledQuantity > 0)
                    {
                        bot.Bought(AveragePrice(bought.Trades));
                    }

                    break;
                case BotMove.SellAll when account.Position - ReservedUnits(id) is > 0 and var units:
                    Submit(OrderRequest.Market(id, Side.Sell, units));
                    break;
            }
        }
    }

    private void Finish()
    {
        Phase = HistoryPhase.Finished;

        // The market is closed: cancel every order still waiting, as an exchange does at the close.
        foreach (var (orderId, open) in _openOrders)
        {
            _book.Cancel(orderId, open.TraderId);
        }

        _openOrders.Clear();
        _stops.Clear();

        var endPrice = _candles[^1].Close;
        var ranking = _seats.Values
            .Select(seat => (Seat: seat, Account: _ledger.Get(seat.TraderId)))
            .Select(x => (x.Seat, x.Account, Value: ValueOf(x.Account, endPrice)))
            .OrderByDescending(x => x.Value)
            .ThenBy(x => x.Seat.Name, StringComparer.Ordinal)
            .Select((x, i) => new HistoryRank(i + 1, x.Seat, x.Account.Cash, x.Account.Position, x.Value, x.Value - StartingCash))
            .ToList();

        // Whole units at 100.00, the rest left as cash: exactly what a player could have bought.
        var holdUnits = StartingCash / PriceIndex.Start;
        var buyAndHold = StartingCash - (holdUnits * PriceIndex.Start) + (holdUnits * endPrice);
        Result = new HistoryResult(ranking, endPrice, buyAndHold, _scenario);
    }

    /// <summary>
    /// Long-only, worst case: a buy must be payable from cash not already promised to other buy orders;
    /// a sell can't exceed the units owned minus those promised to other sells and stops.
    /// </summary>
    private string? CheckRisk(OrderRequest request)
    {
        if (request.Side == Side.Sell)
        {
            return UnitsRejection(request.TraderId, request.Quantity, "sell");
        }

        var free = _ledger.Get(request.TraderId).Cash - ReservedCash(request.TraderId);
        if (request.Type == OrderType.Limit)
        {
            var cost = checked(request.LimitPrice!.Value * request.Quantity);
            return cost > free
                ? $"Not enough cash. This order could cost up to {PriceIndex.Format(cost)}, and you have {PriceIndex.Format(free)} free."
                : null;
        }

        var (units, total) = CostToBuy(request.TraderId, request.Quantity);
        if (units == 0)
        {
            return "Nobody is selling right now. Try a limit order, or wait for the next candle.";
        }

        return total > free
            ? $"Not enough cash. Buying {units} now would cost {PriceIndex.Format(total)}, and you have {PriceIndex.Format(free)} free. You can afford {AffordableBuy(request.TraderId)}."
            : null;
    }

    private string? UnitsRejection(string traderId, long quantity, string verb)
    {
        var owned = _ledger.Get(traderId).Position;
        var free = owned - ReservedUnits(traderId);
        if (quantity <= free)
        {
            return null;
        }

        if (owned == 0)
        {
            return $"You don't own any units to {verb}. Buy some first: this game doesn't allow selling what you don't own.";
        }

        return free == owned
            ? $"You can {verb} at most {free}: that's all you own."
            : $"You can {verb} at most {free}. You own {owned}, but {owned - free} are already set aside for your other sell orders and stop-losses.";
    }

    /// <summary>
    /// Walks up the sellers' prices to cost a market buy exactly. The player's own sell orders are left
    /// out: the book never lets anyone trade with themselves, so it cancels those instead of filling them.
    /// </summary>
    private (long Units, long Cost) CostToBuy(string traderId, long quantity)
    {
        long units = 0;
        long cost = 0;
        foreach (var (price, available) in OthersAsks(traderId))
        {
            var take = Math.Min(available, quantity - units);
            units += take;
            cost = checked(cost + (take * price));
            if (units == quantity)
            {
                break;
            }
        }

        return (units, cost);
    }

    private IEnumerable<(long Price, long Quantity)> OthersAsks(string traderId)
    {
        foreach (var level in _book.GetSnapshot(int.MaxValue).Asks)
        {
            var mine = _openOrders.Values.Where(o => o.TraderId == traderId && o.Side == Side.Sell && o.Price == level.Price).Sum(o => o.Remaining);
            if (level.Quantity - mine > 0)
            {
                yield return (level.Price, level.Quantity - mine);
            }
        }
    }

    /// <summary>A person's resting limit orders plus their stop-losses.</summary>
    private int WaitingOrders(string traderId) =>
        _openOrders.Values.Count(o => o.TraderId == traderId) + _stops.Count(s => s.TraderId == traderId);

    private static string QuantityTooBig() =>
        string.Create(CultureInfo.InvariantCulture, $"One order can be for at most {MaxOrderQuantity:N0} units.");

    private static string TooManyWaiting() =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"You already have {MaxWaitingOrders} orders and stop-losses waiting. Cancel some before adding more.");

    private long ReservedCash(string traderId) =>
        _openOrders.Values.Where(o => o.TraderId == traderId && o.Side == Side.Buy).Sum(o => checked(o.Price * o.Remaining));

    private long ReservedUnits(string traderId) =>
        _openOrders.Values.Where(o => o.TraderId == traderId && o.Side == Side.Sell).Sum(o => o.Remaining) +
        _stops.Where(s => s.TraderId == traderId).Sum(s => s.Quantity);

    /// <summary>Sends an order to the book and books every trade in the ledger. No risk checks: callers do those.</summary>
    private OrderResult Execute(OrderRequest request, bool byStop = false)
    {
        var result = _book.Submit(request);

        // Each person's share of this order's trades, per side, so one order that sweeps three prices
        // becomes one chart mark at its average price rather than three.
        var filled = new Dictionary<(string TraderId, Side Side), (long Quantity, long Notional)>();
        foreach (var trade in result.Trades)
        {
            _ledger.Apply(trade);
            _tape.Add(trade);
            ReduceOpenOrder(trade.MakerOrderId, trade.Quantity);
            TrackCost(trade.BuyerId, Side.Buy, trade, filled);
            TrackCost(trade.SellerId, Side.Sell, trade, filled);

            // The aggressor sees their fill in the reply; a person whose RESTING order filled gets told here.
            var makerId = trade.AggressorSide == Side.Buy ? trade.SellerId : trade.BuyerId;
            if (IsPerson(makerId))
            {
                var verb = trade.AggressorSide == Side.Buy ? "sell" : "buy";
                Log(makerId, $"Your limit {verb} filled: {trade.Quantity} at {PriceIndex.Format(trade.Price)}.");
            }
        }

        foreach (var cancelledId in result.SelfTradeCancelledOrderIds)
        {
            _openOrders.Remove(cancelledId);
        }

        if (result.RestingQuantity > 0)
        {
            _openOrders[result.OrderId] = new OpenOrder(request.TraderId, request.Side, request.LimitPrice!.Value, result.RestingQuantity);
        }

        foreach (var ((traderId, side), (quantity, notional)) in filled)
        {
            RecordFill(traderId, new Fill(
                _nextFill++,
                WarmupCandles + Played - 1,
                side,
                quantity,
                notional / quantity,
                byStop && traderId == request.TraderId));
        }

        return result;
    }

    /// <summary>Keeps a person's average cost up to date and adds the trade to their share of this order.</summary>
    private void TrackCost(string traderId, Side side, Trade trade, Dictionary<(string, Side), (long Quantity, long Notional)> filled)
    {
        // Only people get chart marks and an average price; the house and the computer traders don't need them.
        if (!IsPerson(traderId))
        {
            return;
        }

        var cost = _costs.GetValueOrDefault(traderId);
        _costs[traderId] = side == Side.Buy ? cost.Buy(trade.Quantity, trade.Price) : cost.Sell(trade.Quantity);

        var (quantity, notional) = filled.GetValueOrDefault((traderId, side));
        filled[(traderId, side)] = (quantity + trade.Quantity, checked(notional + (trade.Quantity * trade.Price)));
    }

    private void RecordFill(string traderId, Fill fill)
    {
        if (!_fills.TryGetValue(traderId, out var fills))
        {
            fills = [];
            _fills[traderId] = fills;
        }

        fills.Add(fill);
        if (fills.Count > FillsKept)
        {
            fills.RemoveAt(0);
        }
    }

    private void ReduceOpenOrder(long orderId, long filled)
    {
        if (!_openOrders.TryGetValue(orderId, out var open))
        {
            return;
        }

        var remaining = open.Remaining - filled;
        if (remaining <= 0)
        {
            _openOrders.Remove(orderId);
        }
        else
        {
            _openOrders[orderId] = open with { Remaining = remaining };
        }
    }

    private void Log(string traderId, string text)
    {
        if (!_activity.TryGetValue(traderId, out var log))
        {
            log = [];
            _activity[traderId] = log;
        }

        log.Add(new Activity(_nextActivity++, text));
        if (log.Count > ActivityKept)
        {
            log.RemoveAt(0);
        }
    }

    private HistorySeat AddSeat(HistorySeat seat)
    {
        _ledger.Open(seat.TraderId);
        _seats.Add(seat.TraderId, seat);
        return seat;
    }

    private static long ValueOf(Account account, long price) => account.Cash + (account.Position * price);

    /// <summary>Volume-weighted average price of some fills, rounded down to a whole cent.</summary>
    private static long AveragePrice(IReadOnlyList<Trade> trades)
    {
        var units = trades.Sum(t => t.Quantity);
        return units == 0 ? 0 : trades.Sum(t => t.Price * t.Quantity) / units;
    }

    private sealed record OpenOrder(string TraderId, Side Side, long Price, long Remaining);
}
