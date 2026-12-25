# Lesson 05: Trade Through History

> Time: about 30 minutes. This is the biggest game in the repo, so it's split into three parts:
> A (the ideas), B (the rules in `HistoryRoom.cs`), C (the clock in the API). You need lessons 03 and 04.

## In one sentence

Trade Through History replays a real market one candle at a time through a real order book, where a
"house" market maker posts a ladder of prices around each new close, players buy and sell (with limit
orders and stop-losses) under long-only risk checks, four computer traders follow simple rules, and a
server clock driven by an injected `TimeProvider` plays candle *n* at exactly start + *n* x interval.

---

## Part A: The ideas (no code)

### A1. The game in 30 seconds

1. You choose a time limit (2, 4 or 6 minutes) and starting money (10,000, 100,000 or 1,000,000
   credits), and solo, against computer traders, or with friends.
2. You see a **warm-up**: some candles of a real market's past (20 to 40). You don't know which market
   or which year.
3. Trading opens. Every second or so, a new candle appears (60 to 120 of them in total). You buy, sell,
   and set stop-losses.
4. At the end, the market, dates and story are revealed, and you find out whether you beat simply
   buying at the start and holding.

### A2. Candles

A **candle** summarises a period of time (a day or a week here) with four prices:

```
          High  ---  |          the highest price in the period
                    +-+
          Close --- | |  or Open   (which is on top depends on up or down)
                    | |
          Open  --- | |  or Close
                    +-+
          Low   ---  |          the lowest price in the period
```

**O**pen, **H**igh, **L**ow, **C**lose: "OHLC". The game cares most about the **close**, the last price
of each candle.

```csharp
public readonly record struct Candle(DateTimeOffset OpenTime, long Open, long High, long Low, long Close)
{
    public bool IsValid => Low > 0 && Low <= Math.Min(Open, Close) && High >= Math.Max(Open, Close);
}
```
From [`Candle.cs` lines 7-10](../../src/Tradeground.Game/Charts/Candle.cs#L7-L10). `IsValid` rejects
impossible candles (a low above the close, say).

### A3. Hiding the market: an index that starts at 100.00

If you saw "64,250" you'd guess Bitcoin. If you saw "1.08" you'd guess the euro. So every price is shown
as an **index** where the price when trading starts is exactly **100.00**.

```
index price = real price x 100.00 / real price when trading starts
```

If Bitcoin was 50,000 at the start and later 55,000, you see 100.00 and then 110.00. Same shape, same
percentages, no clue which market it is. And like all money in Tradeground, the index is stored as
whole **cents**: `10000` means 100.00.

### A4. The house: a market maker made of code

An order book needs someone to trade with. In solo mode there's nobody else, so the game has **the
house**: a market maker (lesson 04) that, on every new candle, cancels its old prices and posts a fresh
**ladder** of buy and sell orders around the latest close:

```
     price      side    quantity (10,000-credit game)
    100.68     SELL       248      <- 10th level: 0.68% above
     ...
    100.19     SELL       249
    100.12     SELL       249
    100.05     SELL       249      <- best ask: 0.05% above the close
    ------  close 100.00  ------
     99.95     BUY        250      <- best bid: 0.05% below
     99.88     BUY        250
     ...
     99.32     BUY        251      <- 10th level
```

- 10 prices on each side.
- The nearest is 0.05% from the close; each further level is another 0.07% out.
- Each level holds about the same **money's worth** (at least 25,000 credits, or a quarter of the
  starting money if that's bigger), so quantity per level is that money divided by the price.

### A5. Slippage: why big orders pay more

A small order fits inside the best level. A big one doesn't, so it **walks up the ladder** (lesson 03,
A5), paying more for later units. That extra cost is **slippage**.

Example in a 1,000,000-credit game (each level is 250,000 credits, about 2,498 units). A market buy of
5,000 units at a close of 100.00:

| Level | Price | Units | Cost (credits) |
|---|---|---|---|
| 1 | 100.05 | 2,498 | 249,924.90 |
| 2 | 100.12 | 2,497 | 249,999.64 |
| 3 | 100.19 | 5 | 500.95 |
| Total | | 5,000 | 500,425.49 |

Average price 100.085 instead of 100.05: about 175 credits of slippage. In a 10,000-credit game you
can't even afford one full level, so you never feel it. That's deliberate: the game teaches slippage
when you play big.

### A6. Limit orders wait; the house fills them when it moves

A **limit** buy below the best ask rests on the book (lesson 03). In this game nothing else moves the
book except the house **requoting on each new candle**. So:

- You place "buy 10 at 95.00" while the price is 100.00. It rests.
- The next candle closes at 90.00. The house posts new sell prices around 90, the first at 90.04.
- That house sell **crosses** your 95.00 bid. The house is the incoming order (the aggressor), you're
  the maker, so the trade happens at **your** price, 95.00.

A resting order always fills at its own price.

### A7. Stop-losses: a safety net that triggers on the close

A **stop-loss** says: "If the price falls to X, sell Y units at the market." It limits how much you can
lose. In Tradeground:

- It's checked on each candle's **close**, not on the high or low in between.
- It must be **below** the current price (otherwise it would fire straight away).
- When it fires, it becomes a **market sell**, which fills at the house's bids around the new close.
  In a crash, that can be well **below** your stop price. That's a real lesson: a stop is not a
  guaranteed price.

### A8. Long-only and honest: you can't spend money twice

This game is **long-only**: you can buy, and sell what you own, but never sell what you don't have (no
short selling, unlike Market Maker). And the risk checks assume the worst case:

- **Cash**: a buy must be payable from **free** cash, meaning cash not already promised to your other
  resting buy orders.
- **Units**: a sell can't exceed **free** units, meaning units owned minus those promised to your other
  sell orders **and** your stop-losses.

So your cash and units can never go negative, no matter what fills when.

### A9. The four computer traders

Each has **one simple, fixed rule**, so you can learn by comparing yourself with them. They only look at
closes already revealed (no peeking), use no randomness, and go all-in or all-out.

| Name | Rule |
|---|---|
| **Holly Holder** | Buys with all her money at the start and never sells. |
| **Trend Tom** | Owns the market while the price is above its 10-candle average; sells when it drops below. |
| **Panic Pete** | Buys after three rises in a row; panics out after an 8% drop from the top. |
| **Dip Dana** | Buys after a 5% fall from the recent high; sells once she's 5% up. |

These are cartoon versions of real styles: buy-and-hold, trend following, momentum chasing with a
panic stop, and dip buying (mean reversion).

### A10. The benchmark: did you beat buy-and-hold?

At the end, you're compared with the simplest strategy: put all the starting money into whole units at
exactly 100.00 at the start, and hold to the end. That's the **buy-and-hold benchmark**. It ignores the
house's spread ("before any trading costs"), so Holly Holder, who really pays 100.05, finishes a
little behind it. Beating buy-and-hold is genuinely hard; most active traders in real life don't.

### A11. What happens on each new candle, in order

```
Advance()
  1. Played++ ; the next candle is revealed
  2. QuoteHouse()     the house cancels its old ladder and posts a new one around the new close
                      (this can fill resting player orders it now crosses, at the players' prices)
  3. TriggerStops()   any stop at or above the new close fires as a market sell
  4. RunBots()        each computer trader decides: hold, buy all, or sell all
  5. if it was the last candle: Finish()   cancel everything, value everyone, rank, benchmark
```

---

## Part B: Walk the rules in HistoryRoom.cs

[`HistoryRoom.cs`](../../src/Tradeground.Game/History/HistoryRoom.cs) is long (about 700 lines), but
it's the same pattern as `GameRoom`: an order book, a ledger, risk checks, plus the house, stops, bots
and fills.

### B1. Rebasing, in integers

```csharp
/// <summary>100.00 in cents: the price every game starts at.</summary>
public const long Start = 10_000;

/// Rebases one real price: price x 10000 / startPrice, rounded to the nearest whole cent, with
/// halves rounded up. Done in integers: (2 x price x 10000 + startPrice) / (2 x startPrice) is
/// "add a half, then round down", so no floating point is involved.
public static long Rebase(long price, long startPrice)
{
    ...
    return checked(((2 * price * Start) + startPrice) / (2 * startPrice));
}
```
From [`PriceIndex.cs` lines 13-27](../../src/Tradeground.Game/History/PriceIndex.cs#L13-L27).

The trick: integer division always rounds **down**. To round to the **nearest**, add half the divisor
first. "Half of `startPrice`" might not be a whole number, so everything is doubled: top
`2 x price x 10000 + startPrice`, bottom `2 x startPrice`. Example from a test: price 1, start 6 gives
(20,000 + 6) / 12 = 1,667 (16.67 rounded). No floats anywhere.

The real price when trading starts is the close of the last warm-up candle
([`HistoryScenario.cs` line 35](../../src/Tradeground.Game/History/HistoryScenario.cs#L35)), and the
room rebases every candle once, in its constructor:

```csharp
_candles = scenario.Candles.Select(c => PriceIndex.Rebase(c, scenario.StartPrice)).ToList();
...
_book = new OrderBook("HIST", maxOrderQuantity: 1_000_000_000);
_ledger = new Ledger(startingCash);
_ledger.Open(HouseId);
```
From [`HistoryRoom.cs` lines 124-133](../../src/Tradeground.Game/History/HistoryRoom.cs#L124-L133).

The house gets an ordinary ledger account. It's not special-cased; it trades through the same ledger,
so **cash and units are conserved** across everyone, house included.

### B2. Never a candle from the future

```csharp
/// <summary>The warm-up plus every candle played so far, rebased. Never a candle from the future.</summary>
public IReadOnlyList<Candle> Revealed => _candles.Take(WarmupCandles + Played).ToList();

/// <summary>The latest close: 100.00 until the first play candle.</summary>
public long Price => _candles[WarmupCandles + Played - 1].Close;
```
From [`HistoryRoom.cs` lines 170-174](../../src/Tradeground.Game/History/HistoryRoom.cs#L170-L174).

The API only ever sends `Revealed` to the browser. The rest stays in server memory.

### B3. The house quotes a ladder

```csharp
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
```
From [`HistoryRoom.cs` lines 478-500](../../src/Tradeground.Game/History/HistoryRoom.cs#L478-L500).

1. Cancel every old house order (the `.ToList()` copies the ids first, because you can't remove from a
   dictionary while looping over it).
2. Work out the money per level: `MinLevelNotional` is 2,500,000 cents (25,000 credits), or a quarter
   of the starting money if bigger.
3. For each of the 10 levels, the offset is `close x (5 + 7 x level) / 10,000`. Prices are in **basis
   points** (1 bp = 0.01%), so the ladder looks the same at an index of 40 or 400. `Math.Max(1, ...)`
   keeps at least one cent of spread.
4. Post a bid and an ask. Quantity = money / price.

The constants:

```csharp
public const int HouseLevels = 10;
public const long FirstLevelBasisPoints = 5;
public const long LevelStepBasisPoints = 7;
public const long MinLevelNotional = 2_500_000;
```
From [`HistoryRoom.cs` lines 89-97](../../src/Tradeground.Game/History/HistoryRoom.cs#L89-L97).

Note `Execute`, not `Submit`. The house skips player risk checks (it has no cash limit), but its trades
still go through the book and the ledger. And here's the clever bit: if a new house order **crosses** a
player's resting order, the **book matches them right here**, at the player's price. That's A6 in code,
and it's a test:

```csharp
room.Submit(OrderRequest.Limit("alice", Side.Buy, 9_500, 10)).Status.ShouldBe(OrderStatus.Resting);

room.Advance(); // the price gaps down to 90.00; the house's new sell prices cross Alice's 95.00 bid

var me = room.Account("alice");
me.Units.ShouldBe(10);
me.Cash.ShouldBe(Cash - (10 * 9_500), "a resting order always fills at its own price");
```
From [`HistoryRoomTests.cs` lines 230-236](../../tests/Tradeground.Game.Tests/HistoryRoomTests.cs#L230-L236).

### B4. A player's order: checks, then `Execute`

```csharp
public OrderResult Submit(OrderRequest request)
{
    ArgumentNullException.ThrowIfNull(request);
    if (Phase != HistoryPhase.Running)
    {
        return OrderResult.Rejected(0, Phase == HistoryPhase.Lobby ? "The game hasn't started yet." : "The game is over.");
    }

    if (!_seats.ContainsKey(request.TraderId)) { return OrderResult.Rejected(0, "Unknown player."); }
    if (request.Quantity <= 0) { return OrderResult.Rejected(0, "Choose a quantity of at least 1."); }
    if (request.Type == OrderType.Limit && request.LimitPrice is null or <= 0) { ... }

    if (CheckRisk(request) is { } rejection)
    {
        return OrderResult.Rejected(0, rejection);
    }

    return Execute(request);
}
```
(Condensed from [`HistoryRoom.cs` lines 266-295](../../src/Tradeground.Game/History/HistoryRoom.cs#L266-L295).)

The messages are friendly sentences, because they're shown straight to players.

### B5. Long-only risk: reserved cash and reserved units

First, what's already promised:

```csharp
private long ReservedCash(string traderId) =>
    _openOrders.Values.Where(o => o.TraderId == traderId && o.Side == Side.Buy).Sum(o => checked(o.Price * o.Remaining));

private long ReservedUnits(string traderId) =>
    _openOrders.Values.Where(o => o.TraderId == traderId && o.Side == Side.Sell).Sum(o => o.Remaining) +
    _stops.Where(s => s.TraderId == traderId).Sum(s => s.Quantity);
```
From [`HistoryRoom.cs` lines 666-671](../../src/Tradeground.Game/History/HistoryRoom.cs#L666-L671).

- Reserved cash = for each of my resting buys, price x remaining (the most it could cost).
- Reserved units = my resting sells plus my stop-losses.

Then the check itself:

```csharp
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
        ? $"Not enough cash. Buying {units} now would cost {PriceIndex.Format(total)}, ..."
        : null;
}
```
From [`HistoryRoom.cs` lines 509-534](../../src/Tradeground.Game/History/HistoryRoom.cs#L509-L534).

Three cases:

1. **Sell**: you must have enough free units (below).
2. **Limit buy**: the worst case is that it fills entirely at your limit, so `limit x quantity` must fit
   in free cash.
3. **Market buy**: there's no limit price, so the room works out the **exact** cost by walking up the
   sellers' prices, like the engine will:

```csharp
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
```
From [`HistoryRoom.cs` lines 624-640](../../src/Tradeground.Game/History/HistoryRoom.cs#L624-L640).

`OthersAsks` lists the asks **minus the player's own sells**, because the engine's self-trade prevention
would cancel those rather than fill them
([`HistoryRoom.cs` lines 577-587](../../src/Tradeground.Game/History/HistoryRoom.cs#L577-L587)). The
check mirrors exactly what matching will do.

Units, with three different helpful messages:

```csharp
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
```
From [`HistoryRoom.cs` lines 601-618](../../src/Tradeground.Game/History/HistoryRoom.cs#L601-L618).

The same check protects stop-losses (with the verb "protect"), so you can't sell the same units twice.

### B6. `Execute`: book, ledger, tape, fills

```csharp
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
    ...
```
From [`HistoryRoom.cs` lines 674-696](../../src/Tradeground.Game/History/HistoryRoom.cs#L674-L696).

For each trade: move cash and units (ledger), record it (tape), shrink the maker's open order, update
average costs, and if a **person's resting order** filled while they weren't clicking, add a line to
their activity log ("Your limit buy filled: 10 at 95.00.").

Then each person who traded gets **one fill** for this order, at their average price, stamped with the
current candle index, so the chart can draw a "B" or "S" mark in the right place
([`HistoryRoom.cs` lines 631-640](../../src/Tradeground.Game/History/HistoryRoom.cs#L631-L640)).

### B7. Average cost

```csharp
public readonly record struct CostBasis(long Units, long Cost)
{
    public long? AveragePrice => Units > 0 ? Cost / Units : null;

    public CostBasis Buy(long quantity, long price)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);
        return new CostBasis(Units + quantity, checked(Cost + (quantity * price)));
    }

    public CostBasis Sell(long quantity)
    {
        ...
        if (quantity >= Units)
        {
            return default;
        }

        var remaining = Units - quantity;
        return new CostBasis(remaining, checked(Cost * remaining) / Units);
    }
}
```
From [`CostBasis.cs` lines 14-41](../../src/Tradeground.Game/History/CostBasis.cs#L14-L41).

- **Buy**: add the units and what you paid. Buy 10 at 100 and 10 at 110: 20 units, cost 2,100,
  average 105.
- **Sell**: the units that leave take their share of the cost, so the **average of what's left doesn't
  change**. Sell 5 of the 20: 15 units, cost 2,100 x 15 / 20 = 1,575, average still 105.
- **Sell everything**: reset to zero (`default`), so there's no "average" of nothing.

The chart draws this as "your average buy price": the line the price must stay above for your units to
be in profit. It's the same "average cost" method most brokers show.

### B8. Stop-losses fire on the close

Adding a stop checks it's below the current price and that you have free units, then stores it:

```csharp
if (stopPrice <= 0 || stopPrice >= Price)
{
    return new StopResult(null, $"A stop-loss sells if the price falls to it, so it must be below the current price ({PriceIndex.Format(Price)}).");
}

if (UnitsRejection(traderId, quantity, "protect") is { } rejection)
{
    return new StopResult(null, rejection);
}
```
From [`HistoryRoom.cs` lines 394-402](../../src/Tradeground.Game/History/HistoryRoom.cs#L394-L402).

On each candle:

```csharp
private void TriggerStops(long close)
{
    var triggered = _stops.Where(s => close <= s.StopPrice).ToList();
    foreach (var stop in triggered)
    {
        // Removed first, which releases its units so the market sell below passes the risk check.
        _stops.Remove(stop);
        var result = Execute(OrderRequest.Market(stop.TraderId, Side.Sell, stop.Quantity), byStop: true);
        var sold = result.FilledQuantity;
        ...
        Log(stop.TraderId, text);
    }
}
```
From [`HistoryRoom.cs` lines 502-517](../../src/Tradeground.Game/History/HistoryRoom.cs#L502-L517).

Worked example from the test
([`HistoryRoomTests.cs` lines 209-225](../../tests/Tradeground.Game.Tests/HistoryRoomTests.cs#L209-L225)):
Alice buys 10 and sets a stop at 95.00. A candle closes at 96.00: nothing. The next closes at 94.00:
the house has just requoted around 94.00, with its best bid at 93.96, so the stop sells 10 at **93.96**,
below the 95.00 trigger. Her activity log says "Stop-loss at 95.00 triggered: sold 10 at an average of
93.96."

### B9. Running the bots

```csharp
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
```
From [`HistoryRoom.cs` lines 519-540](../../src/Tradeground.Game/History/HistoryRoom.cs#L519-L540).

Bots trade through `Submit`, the **same risk checks as people**. They only see `Revealed` closes.
`AffordableBuy` walks up the asks to find how many units their free cash buys
([`HistoryRoom.cs` lines 391-407](../../src/Tradeground.Game/History/HistoryRoom.cs#L391-L407)).

Each bot's rule is a small class in
[`ComputerTraders.cs`](../../src/Tradeground.Game/History/ComputerTraders.cs). Look how they avoid
decimals:

```csharp
// Trend Tom: compare close x 10 with the sum of the last 10 closes: the same as close vs the average,
// without dividing (and so without rounding).
var sum = closes.Skip(closes.Count - Window).Sum();
var scaledClose = closes[^1] * Window;
if (!holding && scaledClose > sum) { return BotMove.BuyAll; }
return holding && scaledClose < sum ? BotMove.SellAll : BotMove.Hold;
```
From [`ComputerTraders.cs` lines 88-97](../../src/Tradeground.Game/History/ComputerTraders.cs#L88-L97).

```csharp
// Panic Pete: an 8% drop from the best price since buying: close <= peak x 0.92, in integers.
return close * 100 <= _peak * 92 ? BotMove.SellAll : BotMove.Hold;
...
var threeRises = closes.Count >= 4 && closes[^1] > closes[^2] && closes[^2] > closes[^3] && closes[^3] > closes[^4];
```
From [`ComputerTraders.cs` lines 112-116](../../src/Tradeground.Game/History/ComputerTraders.cs#L112-L116).

`closes[^1]` means "last item", `[^2]` "second to last" (like Python's `closes[-1]`). Multiplying both
sides (close x 100 vs peak x 92) instead of dividing keeps everything in exact integers.

`ComputerTrader` is an **abstract class** with one subclass per bot and a factory with a switch
expression:

```csharp
public static ComputerTrader Create(BotKind kind) => kind switch
{
    BotKind.HollyHolder => new HollyHolder(),
    BotKind.TrendTom => new TrendTom(),
    BotKind.PanicPete => new PanicPete(),
    BotKind.DipDana => new DipDana(),
    _ => throw new ArgumentOutOfRangeException(nameof(kind)),
};
```
From [`ComputerTraders.cs` lines 39-46](../../src/Tradeground.Game/History/ComputerTraders.cs#L39-L46).
That's the **strategy pattern**: same interface (`Decide`), different behaviour.

### B10. The finish and the benchmark

```csharp
private void Finish()
{
    Phase = HistoryPhase.Finished;

    // The market is closed: cancel every order still waiting, as an exchange does at the close.
    foreach (var (orderId, open) in _openOrders) { _book.Cancel(orderId, open.TraderId); }
    _openOrders.Clear();
    _stops.Clear();

    var endPrice = _candles[^1].Close;
    var ranking = ...  // everyone valued at cash + units x endPrice, best first

    // Whole units at 100.00, the rest left as cash: exactly what a player could have bought.
    var holdUnits = StartingCash / PriceIndex.Start;
    var buyAndHold = StartingCash - (holdUnits * PriceIndex.Start) + (holdUnits * endPrice);
    Result = new HistoryResult(ranking, endPrice, buyAndHold, _scenario);
}
```
(Condensed from [`HistoryRoom.cs` lines 477-503](../../src/Tradeground.Game/History/HistoryRoom.cs#L477-L503).)

With 10,000 credits (1,000,000 cents): `holdUnits` = 1,000,000 / 10,000 = 100 units, no leftover. If
the market ends at 120.00, buy-and-hold is worth 100 x 120.00 = 12,000 credits. Holly Holder paid
100.05 so she could only afford 99 units (a test checks that), and ends with a bit less.

Only now, after `Finish`, does the API's mapping read the scenario's title, story, symbol and dates
([`HistoryMapping.cs` lines 71-89](../../src/Tradeground.Api/History/HistoryMapping.cs#L71-L89)).

---

## Part C: The clock

`HistoryRoom` has **no clock** on purpose. Its comment:

```csharp
/// Not thread-safe, like GameRoom: the API gives each room one worker. No clock either: the API's
/// ticker calls <see cref="Advance"/>, so tests can play a whole game in microseconds.
```
From [`HistoryRoom.cs` lines 70-71](../../src/Tradeground.Game/History/HistoryRoom.cs#L70-L71).

The time-keeping lives in the API.

### C1. How long is one candle?

```csharp
// Seconds per candle = time limit / play candles: 2 minutes over 90 candles is 1.33 s each.
Interval = TimeSpan.FromMinutes(minutes) / room.PlayCandles;
```
From [`HistoryRoomActor.cs` lines 44-45](../../src/Tradeground.Api/History/HistoryRoomActor.cs#L44-L45).

### C2. Candle *n* is due at start + *n* x interval

```csharp
private async Task RunAsync(HistoryRoomActor room)
{
    var started = room.StartedAt ?? throw new InvalidOperationException("Mark the room started before starting its clock.");
    var group = hub.Clients.Group(GroupFor(room.Code));

    try
    {
        for (var n = 1; n <= room.PlayCandles; n++)
        {
            var wait = started + (room.Interval * n) - time.GetUtcNow();
            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait, time, room.Stopping);
            }

            var tick = await AskWithRetry(room, r =>
            {
                ...
                var step = r.Advance();
                ...
            });
            ...
            await group.SendAsync(HistoryEvents.CandleRevealed, tick.Candle, room.Stopping);
```
From [`HistoryTicker.cs` lines 32-74](../../src/Tradeground.Api/History/HistoryTicker.cs#L32-L74).

**Why not just "wait one interval, play a candle, repeat"?** Because every loop also spends time doing
work (advancing the room, pushing to browsers). With "wait one interval", that time adds up:

```
"wait interval" each loop:          "due at start + n x interval":
  candle 1 at 1.33 + 0.02             candle 1 at 1.33
  candle 2 at 2.66 + 0.04             candle 2 at 2.66
  ...                                 ...
  candle 90 at 120 + 1.8 s late       candle 90 at 120.00 exactly
```

Working out each deadline **from the start** means lateness never accumulates. If the server stalls for
a moment, the next wait is simply shorter (or zero), and the game catches up. A six-minute game never
lasts longer than six minutes. (That's the same idea as scheduling against a fixed timeline instead of
chaining timeouts with `setTimeout` in JavaScript.)

### C3. `TimeProvider`: time you can fake

Notice `time.GetUtcNow()` and `Task.Delay(wait, time, ...)`. `time` is a `TimeProvider`, injected
through DI (lesson 02). In production it's the real clock:

```csharp
builder.Services.AddSingleton(TimeProvider.System);
```
From [`Program.cs` line 24](../../src/Tradeground.Api/Program.cs#L24).

In tests it's a `FakeTimeProvider` that only moves when told. A whole two-minute game in one line:

```csharp
factory.Clock.Advance(TimeSpan.FromMinutes(2));
var end = await WaitForAsync(client, seat.Code, r => r.Phase == HistoryPhase.Finished);
```
From [`HistoryApiTests.cs` lines 112-113](../../tests/Tradeground.Api.Tests/HistoryApiTests.cs#L112-L113).

Another test advances exactly three intervals and checks exactly three candles arrived, and that no
future candle was sent early
([`HistoryApiTests.cs` lines 134-155](../../tests/Tradeground.Api.Tests/HistoryApiTests.cs#L134-L155)).
Without injected time, you'd have to really wait minutes, and the test would be slow and flaky.

### C4. The clock never gives up

```csharp
/// The clock must never give up on a game. If the room's mailbox is full for a moment (a burst of
/// requests), the candle waits a little and tries again instead of stopping the game for good.
private async Task<T> AskWithRetry<T>(HistoryRoomActor room, Func<HistoryRoom, T> work)
{
    while (true)
    {
        try
        {
            return await room.Ask(work);
        }
        catch (RoomBusyException)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(50), time, room.Stopping);
        }
    }
}
```
From [`HistoryTicker.cs` lines 100-116](../../src/Tradeground.Api/History/HistoryTicker.cs#L100-L116).

A player's request can simply get a 503 and retry. The clock can't be allowed to lose a candle, so it
retries itself (lesson 06 explains the mailbox and `RoomBusyException`).

### C5. Reading the time from other threads safely

The ticker writes "started at" and "finished at"; web requests read them on other threads. A
`DateTimeOffset` is bigger than 64 bits, so another thread could read it **half-written**. The fix: store
the time as a `long` of ticks and read and write it with `Volatile`:

```csharp
public void MarkStarted(DateTimeOffset at) => Volatile.Write(ref _startedAtTicks, at.UtcTicks);
...
private static DateTimeOffset? Read(ref long ticks) =>
    Volatile.Read(ref ticks) is var value and > 0 ? new DateTimeOffset(value, TimeSpan.Zero) : null;
```
From [`HistoryRoomActor.cs` lines 86 and 110-111](../../src/Tradeground.Api/History/HistoryRoomActor.cs#L86-L111).

And "finished" is marked **inside the room's worker**, in the same step as the last `Advance`, so no
request can ever see a finished game with time still on the clock
([`HistoryTicker.cs` lines 56-60](../../src/Tradeground.Api/History/HistoryTicker.cs#L56-L60)).

### C6. Saving results without slowing the game

When the game finishes, the ticker pushes the final view, then saves results for signed-in players
**off the room's worker** (`_ = SaveResultsAsync(...)`): a slow or broken database never holds up or
breaks a game ([`HistoryTicker.cs` lines 80-84 and 138-155](../../src/Tradeground.Api/History/HistoryTicker.cs#L138-L155)).
Rooms are cleaned up 30 minutes after they end (`ExpiresAt` in
[`HistoryRoomActor.cs` lines 75-79](../../src/Tradeground.Api/History/HistoryRoomActor.cs#L75-L79)).

---

## Your turn

### Exercise 1: Test the buy-and-hold benchmark with leftover cash

`HistoryRoom` accepts any starting cash (the API only offers three amounts). Add a test in
[`HistoryRoomTests.cs`](../../tests/Tradeground.Game.Tests/HistoryRoomTests.cs): start with
`1_005_000` cents (10,050 credits), use `Scenarios.WithCloses(12_000)`, join one player, start, and
advance until finished. What should `BuyAndHoldValue` be?

<details><summary>Hint</summary>

`holdUnits` = 1,005,000 / 10,000 = 100 (integer division), leftover = 5,000 cents. Value =
5,000 + 100 x 12,000 = **1,205,000**. Note `WithCloses` pads with the last close, so the final close is
12,000. Use the `do { step = room.Advance(); } while (!step.Finished);` loop from the existing
`After_the_last_candle...` test.
</details>

### Exercise 2: Change Dip Dana's rule and watch a test fail

In `ComputerTraders.cs`, change Dip Dana's dip from 5% to 10% (`recentHigh * 95` to `recentHigh * 90`).
Run `dotnet test tests/Tradeground.Game.Tests --filter Dip_dana`. Read the failure message. Why does it
fail on the **first** assertion? Then undo with `git checkout -- src/Tradeground.Game`.

<details><summary>Hint</summary>

The test's first candle closes at 94.00, a 6% fall from 100.00. That's a dip under the 5% rule but not
under 10%, so Dana never buys and `dana.Position.ShouldBeGreaterThan(0, ...)` fails with the test's own
message "94.00 is 6% below the recent high of 100.00". Good test messages explain the rule.
</details>

### Exercise 3: Trace a stop-loss with the debugger

Put a breakpoint inside `TriggerStops` in `HistoryRoom.cs` and debug the test
`A_stop_loss_sells_at_the_market_when_a_candle_closes_at_or_below_it`. When it stops:

1. What is `close`?
2. Step into `Execute`. What are `result.Trades[0].Price` and `Quantity`?
3. Look at `_book.GetSnapshot()` just before the market sell. What's the best bid, and where did it come
   from?

<details><summary>Answer</summary>

1. `close` is 9,400 (94.00). The breakpoint is hit on the first `Advance` too, with 9,600, where
   nothing triggers.
2. One trade: price 9,396 (93.96), quantity 10.
3. Best bid 9,396: `QuoteHouse` ran just before `TriggerStops` and posted its first bid at
   9,400 - (9,400 x 5 / 10,000) = 9,400 - 4 = 9,396.
</details>

---

## Check yourself

1. The real price was 2,000 when trading started and is now 1,500. What index price does the player see?
2. Why does a big market buy in a 1,000,000-credit game pay a worse average price than a small one?
3. You have a resting buy at 95.00 and the next candle closes at 90.00. At what price do you fill, and why?
4. You own 10 units, have a resting sell for 3 and a stop-loss for 4. How many can you sell now?
5. Why does the ticker compute `started + interval x n` instead of waiting one interval each loop?

<details><summary>Answers</summary>

1. 1,500 x 100.00 / 2,000 = 75.00 (stored as 7,500).
2. Each house level holds a fixed amount of money. A big order uses up the best level and walks up the
   ladder to higher prices: slippage.
3. At 95.00. The house's new ask crosses your resting bid; the house is the aggressor and trades happen at
   the resting (maker) order's price.
4. 10 - 3 - 4 = 3.
5. So lateness never accumulates: each deadline is fixed relative to the start, so the game can't drift
   past its time limit even if some ticks are slow.
</details>

---

## Interview questions

**"How does Trade Through History provide liquidity with only one player?"**

> "A house market maker. On every new candle it cancels its old quotes and posts a ten-level ladder on
> each side of the close, starting 5 basis points away and stepping 7 basis points per level, with roughly
> equal money at each level. So small orders fill at the best price, big orders walk the ladder and feel
> slippage, and resting limit orders fill when the new quotes cross them, at the player's own price. The
> house trades through the same ledger as everyone, so total cash and units are always conserved."

**"How do you stop players spending the same money twice?"**

> "Worst-case risk checks before anything reaches the book. Free cash is cash minus what resting buy
> orders could cost at their limits; free units are units owned minus resting sells and stop-losses. A
> limit buy must fit at its full limit price; a market buy is costed exactly by walking the asks, leaving
> out the player's own sells because self-trade prevention would cancel them. A property test plays
> random games and checks nobody's cash or units ever go negative."

**"How did you make the timed game testable?"**

> "Two decisions. The game room has no clock at all; it just has `Advance()`. The API's ticker owns time,
> and it gets it from an injected `TimeProvider`. In tests I register a `FakeTimeProvider`, advance it by
> two minutes, and the whole game plays instantly and deterministically. The ticker also schedules
> candle n at start plus n times the interval, rather than sleeping one interval per loop, so processing
> time can't make a game run over its limit."

**"Explain a stop-loss, and a weakness of yours."**

> "It's an instruction to sell at the market if the price falls to a level. In my game it triggers on a
> candle's close, turns into a market sell, and fills against the house's bids around the new close, so
> in a crash it can fill below the stop price. That's realistic: a stop limits losses but doesn't
> guarantee a price. Its units are reserved when you set it, so you can't sell them twice."

**"How do your computer traders work?"**

> "Each is a subclass with a one-line rule: buy-and-hold, a 10-candle moving average trend follower, a
> momentum buyer with an 8% trailing stop, and a dip buyer that sells 5% up. They only see revealed
> closes, use no randomness, and go through the same risk checks as players. I keep their maths in
> integers, for example comparing close times 10 with the sum of 10 closes instead of dividing to get an
> average."

---

## Words to know

| Word | Meaning |
|---|---|
| **Candle (OHLC)** | Open, high, low and close prices for one period. |
| **Warm-up** | Candles shown before trading starts, for context. |
| **Index / rebasing** | Showing prices relative to a start value of 100.00. |
| **Basis point (bp)** | 0.01%. 5 bp = 0.05%. |
| **Ladder** | Several price levels of quotes stepping away from a central price. |
| **Liquidity** | How much you can trade without moving the price much. |
| **Slippage** | Paying worse than the best price because your order is large. |
| **Stop-loss** | An instruction to sell at the market if the price falls to a level. |
| **Long-only** | You can own and sell, but never sell what you don't own. |
| **Reserved / free** | Cash or units already promised to open orders, versus what's left. |
| **Average cost** | Total paid for the units you hold, divided by how many you hold. |
| **Benchmark** | A simple strategy to compare against (buy-and-hold). |
| **Moving average** | The average of the last N closes. |
| **Strategy pattern** | Same interface, interchangeable behaviours (the bots). |
| **`TimeProvider`** | .NET's injectable clock; `FakeTimeProvider` in tests. |
| **Drift** | Small delays adding up over many repetitions. |
| **`Volatile`** | Reads and writes that other threads see correctly and completely. |

---

Previous: [Lesson 04: Market Maker and the game rules](04-market-maker-and-game-rules.md) | Next: [Lesson 06: The API](06-the-api.md)
