# Lesson 03: The matching engine, from zero

> Time: about 30 minutes. This is the lesson trading firms care about most. Take it slowly.
> You only need to know `Dictionary`, `SortedDictionary` and `LinkedList` from lesson 02.

## In one sentence

The order book is two sorted lists of waiting orders (buyers and sellers), and the matching engine
takes each new order, trades it against the best waiting prices first (oldest first at the same
price), and leaves whatever is left over waiting on the book.

---

## Part A: The ideas, with no code

### A1. A market is people who want to buy and people who want to sell

Picture a noticeboard at school where people pin notes:

- "I'll **buy** a calculator for $50." That's a **bid**.
- "I'll **sell** a calculator for $55." That's an **ask** (also called an offer).

The noticeboard is the **order book**. Buyers' notes go on the left, sellers' notes go on the right.

```
        BIDS (buyers)                ASKS (sellers)
   price   quantity             price   quantity
   -----   --------             -----   --------
    50        3      <- best     55        2      <- best
    49        5                  56        4
    48        1                  58        1
```

- The **best bid** is the **highest** price anyone will pay (50).
- The **best ask** is the **lowest** price anyone will sell for (55).
- The gap between them (55 - 50 = 5) is the **spread**.

If the best bid is lower than the best ask, nobody agrees, so nothing trades. Everyone waits.

### A2. A trade happens when prices cross

Now someone pins: "I'll buy 2 calculators for $56." They are willing to pay 56, and someone is selling
at 55. Those prices **cross** (56 ≥ 55), so a trade happens straight away.

Two important rules:

1. **The trade happens at the waiting order's price**, 55, not 56. The seller pinned 55 first, and
   the buyer said "up to 56", so 55 is fine for both. The buyer gets a better price than they asked for.
2. The order that was waiting is the **maker** (it made the market). The order that arrived and traded
   is the **taker** or **aggressor**.

### A3. Limit orders and market orders

| Order type | What you say | What happens to the leftover |
|---|---|---|
| **Limit** | "Buy 10, but pay at most 56." | Trades what it can at 56 or better, then **waits** on the book. |
| **Market** | "Buy 10 right now, whatever the price." | Trades what it can, then the rest is **cancelled**. |

A market order never waits. Imagine leaving a "buy at any price" note on the board overnight: someone
could sell to you at a silly price later. Tradeground's engine follows the same rule (we'll see the
exact comment in the code).

### A4. Price-time priority

When several sellers could fill you, who goes first? Two rules, in order:

1. **Price first.** Better price wins. Buyers get the cheapest seller first.
2. **Time second.** At the same price, whoever arrived **earliest** goes first.

It's a queue at each price. Like a deli counter: the cheapest counter first, and at each counter, first
come, first served.

### A5. Partial fills and sweeping

Orders don't have to match exactly in size.

- You want 5, the best seller has 3. You get 3 (a **partial fill**) and keep going for the other 2.
- A big market order may use up the best price, then the next price, then the next. That's called
  **sweeping** or **walking the book**. Each level costs a bit more, so a big order's average price is
  worse than the best price. That extra cost is **slippage** (lesson 05 uses this a lot).

```
Market BUY 4:
   ASKS before                 Trades                    ASKS after
   50 x 1   <- take 1          1 @ 50
   51 x 2   <- take 2          2 @ 51
   52 x 3   <- take 1          1 @ 52                    52 x 2
```

This exact example is a test: [`OrderBookTests.cs` lines 72-83](../../tests/Tradeground.Engine.Tests/OrderBookTests.cs#L72-L83).

### A6. Self-trade prevention

What if your new buy order would match **your own** resting sell order? On a real exchange that's not
allowed: it creates fake trading volume ("wash trading"). Tradeground cancels **your resting order**
instead of trading with it, and carries on matching against other people.

### A7. Why prices are whole numbers

In JavaScript, `0.1 + 0.2 === 0.30000000000000004`. Floating point numbers can't store most decimals
exactly. Do millions of trades with tiny errors and money appears or disappears.

So Tradeground stores every price and quantity as a whole number (a `long`), counted in the smallest
unit, called a **tick**:

- In Market Maker, a contract price is just a whole number like 35.
- In Trade Through History, prices are cents of an index: `10000` means 100.00.

Integer maths is exact and fast. The engine's own comment says it:

```csharp
/// <summary>
/// What a trader asks for. Prices and quantities are integers ("ticks"), never floating point,
/// so 0.1 + 0.2 rounding errors can never create or destroy money.
/// </summary>
```
From [`Orders.cs` lines 36-39](../../src/Tradeground.Engine/Orders.cs#L36-L39).

---

## Part B: The data structures (and why)

The engine needs to do four things fast:

1. Find the **best price** on each side.
2. Find the **oldest order at that price**.
3. **Cancel** any order by id.
4. List the book **in price order** (to draw it on screen).

Here's what it uses:

```
_asks : SortedDictionary<price, PriceLevel>     (lowest price first)
_bids : SortedDictionary<price, PriceLevel>     (highest price first)

          PriceLevel 55                  PriceLevel 56
          +-----------------+            +-----------------+
          | Orders (FIFO):  |            | Orders (FIFO):  |
          |  [A]->[B]->[C]  |            |  [D]            |
          | TotalQuantity   |            | TotalQuantity   |
          +-----------------+            +-----------------+

_ordersById : Dictionary<orderId, LinkedListNode<Order>>
          7 -> node of A     9 -> node of B     12 -> node of C     15 -> node of D
```

### B1. `SortedDictionary`: a red-black tree of price levels

`SortedDictionary<long, PriceLevel>` is a **red-black tree**: a binary search tree that keeps itself
balanced, so it never becomes a long chain. Keys stay sorted.

- Add or remove a price level: **O(log P)**, where P is the number of different prices on that side.
- Get the best (first) price: walk down the left edge of the tree, **O(log P)**.
- List levels in order: just walk the tree in order (needed for the depth snapshot).

Asks use the normal ascending order (lowest first). Bids use a reversed comparer so the **highest**
price comes first:

```csharp
private readonly SortedDictionary<long, PriceLevel> _bids = new(Comparer<long>.Create((a, b) => b.CompareTo(a)));
private readonly SortedDictionary<long, PriceLevel> _asks = new();
```
From [`OrderBook.cs` lines 21-22](../../src/Tradeground.Engine/OrderBook.cs#L21-L22).

That means the matching loop can always say "give me the first level" on either side, and it's the
best price.

### B2. `LinkedList<Order>` per price: a FIFO queue

At each price, orders queue in arrival order. A `LinkedList` gives:

- Add to the back: **O(1)**.
- Look at or remove the front: **O(1)**.
- Remove a node from the **middle**, if you already hold the node: **O(1)**. (An array would need to
  shift everything after it: O(n).)

That last point is why it's a linked list and not a `Queue<T>`: cancels remove from the middle.

### B3. `Dictionary<long, LinkedListNode<Order>>`: jump to any order

To cancel order 12, you don't want to search every level. The dictionary maps **order id to its exact
node** in its level's linked list: **O(1)** average lookup. Then the node can be unlinked in O(1).

### B4. The Big-O summary

| Operation | Steps | Cost |
|---|---|---|
| Rest a new order | find or create the level (tree), append to list, add to dictionary | O(log P) |
| Cancel an order | dictionary lookup, find its level (tree), unlink node, maybe remove empty level | O(log P), and O(1) to find the order inside its level |
| Best bid / best ask | first key of the tree | O(log P) |
| One fill | front of the list, update numbers | O(1) |
| Market order that fills k orders across L levels | k fills + L level removals | O(k + L log P) |
| Snapshot of the top d levels | walk d levels in order | O(log P + d) |

P is the number of **distinct prices**, which is small (in Trade Through History the house quotes 10
per side). So everything is close to constant time in practice.

### B5. Why not something else?

- **A sorted array of orders**: inserting in the middle shifts everything: O(n).
- **A heap (priority queue)**: best price is O(1), but cancelling an arbitrary order and listing levels
  in order are both awkward.
- **One big list of all orders**: finding the best price means scanning everything: O(n).

The tree + linked list + dictionary combo is the classic textbook design for a limit order book.

---

## Part C: Walk the real code

Everything is in two files: [`Orders.cs`](../../src/Tradeground.Engine/Orders.cs) (the data shapes)
and [`OrderBook.cs`](../../src/Tradeground.Engine/OrderBook.cs) (the logic). Open `OrderBook.cs` next to
this page.

### C1. The class comment: single-threaded on purpose

```csharp
/// NOT thread-safe, on purpose. Each book is owned by exactly one thread (see RoomActor in the API),
/// which removes the need for locks and makes every run deterministic: the same orders in the same
/// sequence always produce the same trades.
```
From [`OrderBook.cs` lines 8-10](../../src/Tradeground.Engine/OrderBook.cs#L8-L10).

Real exchanges do this too: matching for one instrument runs on one thread. Locks are slow and make
the order of events unpredictable. Instead, the API makes sure only one thread ever touches a book
(lesson 06).

### C2. Fields, constructor and properties

```csharp
private long _nextOrderId = 1;
private long _nextSequence = 1;

public OrderBook(string symbol, long maxOrderQuantity = 1_000_000)
{
    ArgumentException.ThrowIfNullOrWhiteSpace(symbol);
    ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxOrderQuantity);
    ...
}

public long? BestBid => _bids.Count > 0 ? _bids.Keys.First() : null;
public long? BestAsk => _asks.Count > 0 ? _asks.Keys.First() : null;
public int OpenOrderCount => _ordersById.Count;
public long LastSequence => _nextSequence - 1;
```
From [`OrderBook.cs` lines 25-41](../../src/Tradeground.Engine/OrderBook.cs#L25-L41).

- Two counters: one gives each order an id, the other stamps every event (a resting order or a trade)
  with an increasing **sequence number**. Sequence numbers are how "time" is measured in price-time
  priority, and how clients can throw away old snapshots that arrive late (lesson 07).
- `ThrowIfNullOrWhiteSpace` / `ThrowIfNegativeOrZero` are **guard clauses**: fail immediately on bad
  input.
- `BestBid` is `long?` because an empty side has no best price.

### C3. `Submit`, part 1: validate

```csharp
public OrderResult Submit(OrderRequest request)
{
    ArgumentNullException.ThrowIfNull(request);

    var orderId = _nextOrderId++;
    var rejection = Validate(request);
    if (rejection is not null)
    {
        return OrderResult.Rejected(orderId, rejection);
    }
```
From [`OrderBook.cs` lines 43-52](../../src/Tradeground.Engine/OrderBook.cs#L43-L52).

Every order gets an id, even rejected ones. `Validate` returns a reason string or `null`:

```csharp
if (string.IsNullOrWhiteSpace(request.TraderId)) return "Trader id is required.";
if (!Enum.IsDefined(request.Side) || !Enum.IsDefined(request.Type))
                                                 return "Side must be Buy or Sell, and type must be Limit or Market.";
if (request.Quantity <= 0)                       return "Quantity must be positive.";
if (request.Quantity > MaxOrderQuantity)         return $"Quantity must be at most {MaxOrderQuantity}.";

return request.Type switch
{
    OrderType.Limit when request.LimitPrice is null or <= 0 => "Limit orders need a positive limit price.",
    OrderType.Market when request.LimitPrice is not null => "Market orders must not have a limit price.",
    _ => null,
};
```
(Condensed from [`OrderBook.cs` lines 191-221](../../src/Tradeground.Engine/OrderBook.cs#L191-L221).)

A rejected order is a **normal result**, not an exception. Exchanges send "reject" messages; they don't
crash.

Why the `Enum.IsDefined` check? In C# an enum is really a number, and JSON will happily turn `7` into a
`Side`. The matching loop treats "not Buy" as a sell and "not Limit" as a market order, so an unknown
value could sneak a strange order onto the book. The engine refuses anything that isn't one of the
named values. (Lesson 11 covers the other checks added for the same reason.)

### C4. `Submit`, part 2: the matching loop

```csharp
var trades = new List<Trade>();
var selfTradeCancels = new List<long>();
var remaining = request.Quantity;
var opposite = request.Side == Side.Buy ? _asks : _bids;

while (remaining > 0 && opposite.Count > 0)
{
    var level = opposite.Values.First();
    if (request.Type == OrderType.Limit && !Crosses(request.Side, request.LimitPrice!.Value, level.Price))
    {
        break;
    }

    remaining = MatchAgainstLevel(request, orderId, remaining, level, trades, selfTradeCancels);

    if (level.Orders.Count == 0)
    {
        opposite.Remove(level.Price);
    }
}
```
From [`OrderBook.cs` lines 54-73](../../src/Tradeground.Engine/OrderBook.cs#L54-L73).

Line by line:

1. A buy matches against **asks**; a sell matches against **bids**. That's `opposite`.
2. Keep going while there's quantity left **and** the other side isn't empty.
3. Take the **best** level (first in the sorted tree).
4. For a **limit** order, stop if the price doesn't cross. A market order has no limit, so it never
   stops here.
5. Trade against the orders at this level (next section). It returns how much is still unfilled.
6. If the level is now empty, remove it from the tree so the next best price becomes first.

`Crosses` is one line:

```csharp
private static bool Crosses(Side side, long limitPrice, long restingPrice) =>
    side == Side.Buy ? limitPrice >= restingPrice : limitPrice <= restingPrice;
```
From [`OrderBook.cs` lines 223-224](../../src/Tradeground.Engine/OrderBook.cs#L223-L224). A buyer
crosses if they'll pay at least the ask; a seller crosses if they'll accept at most the bid.

### C5. `MatchAgainstLevel`: time priority and self-trade prevention

```csharp
while (remaining > 0 && level.Orders.First is { } node)
{
    var maker = node.Value;

    // Self-trade prevention ("cancel resting"): a trader can never trade with themselves.
    // Real exchanges do this to stop fake volume; we do it so nobody can farm ratings.
    if (maker.TraderId == request.TraderId)
    {
        selfTradeCancels.Add(maker.Id);
        RemoveResting(node);
        continue;
    }
```
From [`OrderBook.cs` lines 123-134](../../src/Tradeground.Engine/OrderBook.cs#L123-L134).

- `level.Orders.First` is the **oldest** order at this price: that's **time priority**.
- If it belongs to the same trader, cancel it (remember its id so the caller knows), and look at the
  next one. The incoming order is **not** stopped; it keeps matching other people.

```csharp
    var quantity = Math.Min(remaining, maker.Remaining);
    remaining -= quantity;
    maker.Remaining -= quantity;
    level.TotalQuantity -= quantity;
```
From [`OrderBook.cs` lines 136-139](../../src/Tradeground.Engine/OrderBook.cs#L136-L139).

The trade size is the smaller of the two. That's how **partial fills** work on both sides: either the
incoming order runs out, or the maker does, or both. The level keeps a running total, so the snapshot
doesn't have to add up orders each time.

```csharp
    var isBuy = request.Side == Side.Buy;
    trades.Add(new Trade(
        Sequence: _nextSequence++,
        Price: level.Price,
        Quantity: quantity,
        BuyOrderId: isBuy ? orderId : maker.Id,
        SellOrderId: isBuy ? maker.Id : orderId,
        BuyerId: isBuy ? request.TraderId : maker.TraderId,
        SellerId: isBuy ? maker.TraderId : request.TraderId,
        AggressorSide: request.Side));
```
From [`OrderBook.cs` lines 141-150](../../src/Tradeground.Engine/OrderBook.cs#L141-L150).

`Price: level.Price`: the trade is at the **maker's** price. The aggressor never pays more than they
offered, and gets a better price if the book allows. `AggressorSide` records who crossed the spread
(useful for the trade tape: a buy aggressor means someone "lifted the offer").

```csharp
    if (maker.Remaining == 0)
    {
        level.Orders.RemoveFirst();
        _ordersById.Remove(maker.Id);
    }
}

return remaining;
```
From [`OrderBook.cs` lines 152-159](../../src/Tradeground.Engine/OrderBook.cs#L152-L159).

A fully filled maker leaves the queue (O(1)) and the id map.

### C6. `Submit`, part 3: what happens to the leftover

```csharp
var filled = request.Quantity - remaining;

if (remaining == 0)
{
    return new OrderResult(orderId, OrderStatus.Filled, trades, filled, 0, selfTradeCancels, null);
}

if (request.Type == OrderType.Market)
{
    // Market orders never rest: a market order with no price limit sitting on the book
    // would be filled at any price later, which is almost never what the trader wants.
    return new OrderResult(orderId, OrderStatus.RemainderCancelled, trades, filled, 0, selfTradeCancels, null);
}

Rest(new Order(orderId, request.TraderId, request.Side, request.LimitPrice!.Value, remaining, _nextSequence++));
var status = filled > 0 ? OrderStatus.PartiallyFilled : OrderStatus.Resting;
return new OrderResult(orderId, status, trades, filled, remaining, selfTradeCancels, null);
```
From [`OrderBook.cs` lines 75-91](../../src/Tradeground.Engine/OrderBook.cs#L75-L91).

Three endings:

| Situation | Status |
|---|---|
| Nothing left | `Filled` |
| Market order with some left | `RemainderCancelled` (leftover thrown away) |
| Limit order with some left | `Resting` (no fills) or `PartiallyFilled` (some fills), and the leftover goes on the book |

The resting order gets the **next sequence number**, so it's behind everyone already at that price.

### C7. `Rest` and `RemoveResting`: keeping the three structures in sync

```csharp
private void Rest(Order order)
{
    var side = order.Side == Side.Buy ? _bids : _asks;
    if (!side.TryGetValue(order.Price, out var level))
    {
        level = new PriceLevel(order.Price);
        side.Add(order.Price, level);
    }

    _ordersById[order.Id] = level.Orders.AddLast(order);
    level.TotalQuantity += order.Remaining;
}
```
From [`OrderBook.cs` lines 162-173](../../src/Tradeground.Engine/OrderBook.cs#L162-L173).

Find or create the price level (O(log P)), add the order to the **back** of its queue, and store the
returned node in the id map. `AddLast` returns the node, which is exactly what cancel needs later.

```csharp
private void RemoveResting(LinkedListNode<Order> node)
{
    var order = node.Value;
    var side = order.Side == Side.Buy ? _bids : _asks;
    var level = side[order.Price];

    level.Orders.Remove(node);
    level.TotalQuantity -= order.Remaining;
    _ordersById.Remove(order.Id);

    if (level.Orders.Count == 0)
    {
        side.Remove(order.Price);
    }
}
```
From [`OrderBook.cs` lines 175-189](../../src/Tradeground.Engine/OrderBook.cs#L175-L189).

Undo all three: unlink the node (O(1)), fix the level's total, forget the id, and drop the level if it's
empty. Forgetting any one of those would leave the structures disagreeing, which is exactly the kind of
bug property tests catch (Part D).

### C8. `Cancel`: only the owner

```csharp
public bool Cancel(long orderId, string traderId)
{
    if (!_ordersById.TryGetValue(orderId, out var node) || node.Value.TraderId != traderId)
    {
        return false;
    }

    RemoveResting(node);
    return true;
}
```
From [`OrderBook.cs` lines 95-104](../../src/Tradeground.Engine/OrderBook.cs#L95-L104).

Unknown id, or someone else's order: `false`. Otherwise remove it. Simple, and the API turns `false`
into a 404.

### C9. `GetSnapshot`: the view everyone sees

```csharp
public BookSnapshot GetSnapshot(int depth = 10)
{
    ArgumentOutOfRangeException.ThrowIfNegativeOrZero(depth);
    return new BookSnapshot(Symbol, LastSequence, Aggregate(_bids, depth), Aggregate(_asks, depth));
}

private static List<DepthLevel> Aggregate(SortedDictionary<long, PriceLevel> side, int depth) =>
    side.Values
        .Take(depth)
        .Select(level => new DepthLevel(level.Price, level.TotalQuantity, level.Orders.Count))
        .ToList();
```
From [`OrderBook.cs` lines 109-113](../../src/Tradeground.Engine/OrderBook.cs#L109-L113) and
[lines 226-230](../../src/Tradeground.Engine/OrderBook.cs#L226-L230).

A snapshot shows **price levels**, not individual orders: price, total quantity, and how many orders.
That's what "market depth" means. It never reveals **who** is at each level. `LastSequence` lets a
client ignore a snapshot older than the one it already has.

### C10. `PriceLevel`

```csharp
private sealed class PriceLevel(long price)
{
    public long Price { get; } = price;
    public LinkedList<Order> Orders { get; } = new();
    public long TotalQuantity { get; set; }
}
```
From [`OrderBook.cs` lines 232-237](../../src/Tradeground.Engine/OrderBook.cs#L232-L237).

`private` and nested: nobody outside the book can even see this type.

---

## Part D: How we know it's correct

### Example tests: one rule each

Each test name reads like a rule of the market. For example:

```csharp
[Fact]
public void At_the_same_price_the_earlier_order_matches_first()
{
    _book.Submit(OrderRequest.Limit("first", Side.Sell, price: 50, quantity: 1));
    _book.Submit(OrderRequest.Limit("second", Side.Sell, price: 50, quantity: 1));

    var result = _book.Submit(OrderRequest.Limit("bob", Side.Buy, price: 50, quantity: 1));

    result.Trades.ShouldHaveSingleItem().SellerId.ShouldBe("first");
}
```
From [`OrderBookTests.cs` lines 46-55](../../tests/Tradeground.Engine.Tests/OrderBookTests.cs#L46-L55).

### Property tests: rules that hold for **any** order flow

[`OrderBookPropertyTests.cs`](../../tests/Tradeground.Engine.Tests/OrderBookPropertyTests.cs) uses
**FsCheck** to generate hundreds of random sequences of orders and cancels (4 traders, prices clustered
around 100 so they often cross) and checks rules that must always be true:

- **The book is never crossed.** If best bid ≥ best ask, a trade that should have happened didn't.
- **Every order is accounted for.** Filled + resting = ordered (limit); market orders never rest.
- **Trades respect both prices.** Nobody pays more than their limit or sells below it.
- **The book matches a simple model.** A trivially simple model (a dictionary of "order id to what
  should still be resting") is updated from every result, and the real, optimised book must agree with
  it exactly: same open orders, same remaining quantities, same totals.
- **Same orders, same trades.** Run it twice, get identical results (determinism).

If a property fails, FsCheck **shrinks** the random input to the smallest sequence that still fails, so
you get a tiny example to debug.

---

## Part E: How fast is it?

There's a benchmark in [`MatchingBenchmarks.cs`](../../benchmarks/Tradeground.Benchmarks/MatchingBenchmarks.cs)
using **BenchmarkDotNet**. It builds realistic orders (16 traders, prices 95 to 105 so they cross,
quantities 1 to 19, about 1 in 10 market orders) and submits them all to a fresh book.

The measured results, from the README (on .NET 10, one core of a laptop):

| Orders | Time | Throughput | Allocation |
|---|---|---|---|
| 10,000 | 1.7 ms | | |
| 100,000 | **24 ms** | about **4 million orders a second** | about **540 bytes per order** |

How to read those:

- 100,000 / 0.024 s ≈ 4.2 million orders a second.
- The `[MemoryDiagnoser]` attribute measures allocations. Allocations matter because the garbage
  collector has to clean them up, which causes pauses. 540 bytes per order covers the `OrderResult`,
  the trade list, resting `Order` objects and linked list nodes.

Run it yourself with `dotnet run -c Release --project benchmarks/Tradeground.Benchmarks`. Always
`Release`: debug builds are much slower and the numbers would be meaningless.

**Be honest in interviews**: real exchange engines are written to allocate almost nothing per order
and measure latency in microseconds per order on tuned hardware. Tradeground's engine is "fast for a
game, clean and correct", and you know where the allocations come from. That honesty impresses
interviewers more than pretending.

---

## Your turn

### Exercise 1: Write a test for a rule

Add a test to [`OrderBookTests.cs`](../../tests/Tradeground.Engine.Tests/OrderBookTests.cs) that
proves: **a sell limit order that crosses several bids gets filled at each bid's own price, best first,
and the remainder rests.**

Set up bids at 52 (qty 1) and 51 (qty 1). Submit a sell limit at 50 for 3. Expect two trades at 52 and
51, status `PartiallyFilled`, 1 resting, and best ask 50.

<details><summary>Hint</summary>

```csharp
[Fact]
public void A_crossing_sell_fills_the_best_bids_first_then_rests()
{
    _book.Submit(OrderRequest.Limit("a", Side.Buy, price: 51, quantity: 1));
    _book.Submit(OrderRequest.Limit("b", Side.Buy, price: 52, quantity: 1));

    var result = _book.Submit(OrderRequest.Limit("seller", Side.Sell, price: 50, quantity: 3));

    result.Trades.Select(t => t.Price).ShouldBe(new[] { 52L, 51L });
    result.Status.ShouldBe(OrderStatus.PartiallyFilled);
    result.RestingQuantity.ShouldBe(1);
    _book.BestAsk.ShouldBe(50);
    _book.BestBid.ShouldBe(null);
}
```
</details>

### Exercise 2: Break price-time priority, watch tests fail

In `Rest`, change `level.Orders.AddLast(order)` to `level.Orders.AddFirst(order)` (newest first). Run
`dotnet test tests/Tradeground.Engine.Tests`. Which tests fail? Read the FsCheck output: what's the
smallest failing input it found? Then undo with `git checkout -- src/Tradeground.Engine`.

<details><summary>Hint</summary>

`At_the_same_price_the_earlier_order_matches_first` fails. Interesting surprise: the property tests
probably still pass. They check invariants (never crossed, everything accounted for, prices respected,
quantities match the model), and serving the newest order first breaks none of those. Lesson: property
tests and example tests catch different bugs, which is why the repo has both.
</details>

### Exercise 3: Draw the book by hand

On paper, start with an empty book and apply these in order. After each, draw both sides and list any
trades (price, quantity, buyer, seller):

1. alice: sell limit 5 @ 101
2. bob: sell limit 3 @ 100
3. carol: buy limit 4 @ 99
4. dave: buy market 6
5. alice: buy limit 2 @ 101

Then turn it into a test and check yourself.

<details><summary>Answer</summary>

After 1-3: asks 100x3 (bob), 101x5 (alice); bids 99x4 (carol).
Step 4: dave buys 3 @ 100 from bob, then 3 @ 101 from alice. Asks: 101x2 (alice). Status `Filled`.
Step 5: alice's buy at 101 would match her own resting sell at 101. Self-trade prevention cancels her
resting sell; nothing else is left at or below 101, so her buy rests: bids 101x2 (alice), 99x4 (carol);
asks empty. `SelfTradeCancelledOrderIds` contains her sell order's id.
</details>

---

## Check yourself

1. Best bid is 50, best ask is 52. A buy limit at 51 arrives. What happens?
2. A buy limit at 60 meets a resting sell at 55. At what price do they trade, and why?
3. Why does each price level use a `LinkedList` rather than a `List`?
4. What happens to the unfilled part of a market order?
5. Why does the engine use `long` for prices instead of `double`?

<details><summary>Answers</summary>

1. Nothing trades (51 < 52). It rests as the new best bid, so the spread narrows to 51/52.
2. At 55, the resting (maker) order's price. The maker set the price first; the taker said "up to 60",
   so 55 satisfies both.
3. Cancels remove orders from the middle of the queue. With the node from the id map, a linked list
   removes it in O(1); a list would shift every later element, O(n).
4. It's cancelled (`RemainderCancelled`). Market orders never rest, because a resting order with no
   price limit could later fill at any price.
5. Floating point can't store most decimals exactly, so rounding errors could create or destroy money.
   Integers in the smallest unit (ticks or cents) are exact.
</details>

---

## Interview questions

**"Design a limit order book. What data structures would you use?"**

> "In my project each side is a `SortedDictionary` keyed by price, which is a red-black tree, so adding
> or removing a price level is O(log P) and the best price is the first key. Bids use a reversed
> comparer so the highest is first. Each price level is a FIFO linked list of orders, which gives time
> priority, and a dictionary maps order id to its linked list node, so a cancel finds the order in O(1)
> and unlinks it in O(1) once the level is found. Each level also keeps a running total so a depth
> snapshot doesn't need to add up orders."

**"What is price-time priority?"**

> "Orders are matched best price first, and at the same price, earliest first. In my engine the sorted
> tree gives the price part and the linked list at each level gives the time part. Every resting order
> gets an increasing sequence number when it arrives, and trades always execute at the resting order's
> price, so the aggressor gets any price improvement."

**"How does your engine handle concurrency?"**

> "It doesn't, deliberately. The book isn't thread-safe; each book is owned by exactly one worker
> thread through an actor in the API. That removes locks from the hot path and makes it deterministic:
> the same sequence of orders always produces the same trades, which I check with a property test.
> It's the same idea exchanges use: one matching thread per instrument."

**"How do you know your matching engine is correct?"**

> "Three layers. Example tests where each test name is a market rule, like 'at the same price the
> earlier order matches first'. Property-based tests with FsCheck that generate hundreds of random order
> flows and check invariants: the book is never crossed, every order is accounted for, trades happen at
> the maker's price and respect both limits, no self-trades, and the same orders always give the same
> trades. And a model-based test that tracks what should be resting in a plain dictionary and checks the
> optimised book agrees exactly."

**"How fast is it?"**

> "BenchmarkDotNet on one laptop core matched 100,000 realistic orders in about 24 milliseconds, roughly
> 4 million orders a second, with about 540 bytes allocated per order. That's plenty for a game. A real
> exchange would push allocations towards zero with pooling and preallocated structures, and measure
> tail latency, which would be my next step if I needed it."

---

## Words to know

| Word | Meaning |
|---|---|
| **Bid** | An order to buy at a price. |
| **Ask / offer** | An order to sell at a price. |
| **Spread** | Best ask minus best bid. |
| **Limit order** | Trade at this price or better; the rest waits on the book. |
| **Market order** | Trade now at the best prices available; the rest is cancelled. |
| **Maker** | The resting order that was already on the book. |
| **Taker / aggressor** | The incoming order that crossed the spread and traded. |
| **Price-time priority** | Best price first; same price, earliest first. |
| **Partial fill** | Only part of the order traded. |
| **Sweep / walk the book** | A big order trading through several price levels. |
| **Slippage** | Paying worse than the best price because of size. |
| **Crossed book** | Best bid ≥ best ask with no trade: a bug. |
| **Tick** | The smallest price step, stored as a whole number. |
| **Depth / snapshot** | Price levels with total quantity, without who placed them. |
| **Self-trade prevention** | A trader's order never matches their own resting order. |
| **Red-black tree** | A self-balancing binary search tree; O(log n) insert, remove, find. |
| **Property-based test** | A test that checks a rule against many random inputs. |

---

Previous: [Lesson 02: C# essentials](02-csharp-essentials.md) | Next: [Lesson 04: Market Maker and the game rules](04-market-maker-and-game-rules.md)
