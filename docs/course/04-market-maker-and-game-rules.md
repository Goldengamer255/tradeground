# Lesson 04: Market Maker and the game rules

> Time: about 30 minutes. Part A is pure trading ideas, no code. Part B walks the rules in
> `GameRoom.cs`, `Ledger.cs` and `DeterministicRandom.cs`. You need lesson 03 first.

## In one sentence

Market Maker is a game where everyone trades a contract worth the sum of hidden dice, which teaches how
trading firms quote prices from partial information, and the code behind it enforces three money rules:
cash only ever moves between players (a double-entry ledger), nobody can risk more than a limit even in
the worst case (pre-trade risk), and at the end every profit is someone else's loss (P&L sums to zero).

---

## Part A: What a market maker is (no code)

### A1. The airport currency booth

You land in Sydney with New Zealand dollars. At the airport there's a currency booth with a board:

```
                 WE BUY        WE SELL
   AUD           1.05 NZD      1.15 NZD
```

- If you **sell** them 1 Australian dollar, they pay you 1.05 NZD. That's their **bid**.
- If you **buy** 1 Australian dollar, you pay 1.15 NZD. That's their **ask**.
- The gap, 0.10, is the **spread**. That's how the booth earns money.

The booth doesn't need to guess whether the Australian dollar will go up or down. If, during the day, as
many people sell AUD to them as buy AUD from them, they earn the spread on every pair of trades and end
the day with no AUD left. That's **market making**: always being ready to buy and sell, and earning the
gap.

Professional market-making firms do exactly this on stock exchanges, for shares, options, futures and
currencies, millions of times a day.

### A2. The two dangers for a market maker

The booth's life isn't risk free:

1. **Inventory risk.** If lots of people sell AUD to the booth and nobody buys, the booth ends up holding
   a pile of AUD. If the AUD then falls, the booth loses money on the pile.
2. **Adverse selection.** Some customers know something the booth doesn't. If a traveller has just read
   that the AUD is about to fall, they'll rush to sell to the booth before it changes its prices. The
   booth trades the most with exactly the people it should least want to trade with.

What does a smart booth do? It **moves its prices**. If everyone is selling to it, it lowers both its bid
and ask, so selling is less attractive and buying more attractive. It **learns from the trades**.

### A3. Fair value: what is the thing really worth?

To quote good prices, a market maker needs an estimate of the **fair value**: what the thing is really
worth on average. Then it quotes a bid a bit below and an ask a bit above.

```
           bid          fair value          ask
   ---------|----------------|----------------|---------
           36              37.5              39
```

In real markets nobody knows the fair value for certain. In Tradeground's Market Maker, there **is** a
true value, it's just hidden. That makes it perfect for learning.

### A4. Ten Dice: a hidden value you can reason about

The *Ten Dice* mode, from its JSON file:

```json
"description": "The contract settles at the sum of ten hidden six-sided dice. You see one die; others see theirs. Trade on what you know, and on what other people's trading tells you.",
...
"startingCash": 10000,
"maxPosition": 50,
"maxOrderQuantity": 20,
...
"hiddenValue": {
  "diceCount": 10,
  "diceSides": 6,
  "valuePerPip": 1,
```
From [`trader-dice.mode.json`](../../src/Tradeground.Game/Modes/trader-dice.mode.json).

So the contract is worth `(sum of 10 dice) x 1` at the end. Let's estimate it.

**With no information.** One six-sided die averages (1+2+3+4+5+6) / 6 = **3.5**. Ten dice average
10 x 3.5 = **35**. So before you know anything, fair value is 35.

**With your private die.** Say you see that die #4 rolled a **6**. Then the fair value for you is:

```
  what you know  +  average of what you don't
      6          +     9 x 3.5   =   6 + 31.5   =   37.5
```

**With news.** The host reveals "News: die #7 rolled a 1." Now everyone knows die #7. For you:

```
   6 + 1  +  8 x 3.5   =   7 + 28   =   35
```

This is the whole lesson of the game, and the browser app does exactly this maths:

```csharp
/// <summary>
/// The lesson of Market Maker: price = what you know + the average of what you don't.
/// Pure maths, so it's unit tested.
/// </summary>
public static class FairValue
{
    public static Estimate Of(ModeSummary mode, IReadOnlyDictionary<int, int> known)
    {
        ...
        long sum = known.Values.Sum();
        var unknown = mode.DiceCount - known.Count;
        var averageRoll = (mode.DiceSides + 1) / 2m;

        return new Estimate(
            (sum + (unknown * averageRoll)) * mode.ValuePerPip,      // fair value
            (sum + unknown) * mode.ValuePerPip,                       // lowest possible (all 1s)
            (sum + ((long)unknown * mode.DiceSides)) * mode.ValuePerPip, // highest possible (all 6s)
            known.Count);
    }
```
From [`FairValue.cs` lines 8-29](../../src/Tradeground.Web/Services/FairValue.cs#L8-L29).

Notice it runs in the **browser** using only what that player may know: the dice *shape* (10 dice, 6
sides, which is public) and the clues they've seen. It never sees other players' dice. The dice values
stay on the server.

### A5. Spreads, and learning from other people's trades

Everyone in the room has a different private die. So everyone has a slightly different fair value.
That's what makes trading happen:

- You saw a 6 (fair value 37.5). You quote: bid 36, ask 39.
- Someone who saw a 1 (fair value 32.5) thinks 36 is expensive, so they **sell to your bid** at 36.
- Now you've learned something: someone was keen to sell at 36. Maybe they saw a low die. Maybe you
  should lower your prices. That's **adverse selection** in action, and **price discovery**: the market
  price drifts towards the truth as information leaks out through trades.

A **wider** spread protects you from being picked off by people who know more, but fewer people trade
with you. A **narrower** spread trades more but risks more. Choosing the spread is the market maker's
craft.

### A6. Why this teaches how trading firms think

Market-making firms are well known for using estimation, probability and trading games in their
interviews, because the job is exactly this:

- Turn partial information into a fair value (**expected value**).
- Quote around it and earn the spread.
- Update quickly when other people's trades tell you something.
- Keep risk limited so one bad guess can't sink you.

Tradeground makes you do all four with dice instead of shares. In an interview you can say "I built a
game that teaches this", and then explain the maths.

### A7. Lemonade Stand: the same game for younger players

```json
"description": "At the end of the round, every jug of lemonade is worth 2 coins for each lemon in the six hidden crates. You get to peek inside one crate. ...",
"startingCash": 1000,
"maxPosition": 10,
"maxOrderQuantity": 5,
"hiddenValue": { "diceCount": 6, "diceSides": 10, "valuePerPip": 2, ... }
```
From [`explorer-lemonade.mode.json`](../../src/Tradeground.Game/Modes/explorer-lemonade.mode.json).

Six "crates" (10-sided dice), 2 coins per lemon. No-information fair value: 6 x 5.5 x 2 = **66 coins**.
Same rules, friendlier words.

**Game modes are data, not code.** A new lesson is a new JSON file. They're loaded and checked at
startup ([`ModeCatalog.cs`](../../src/Tradeground.Game/ModeCatalog.cs)): a bad file stops the app
before any player sees it.

---

## Part B: Walk the real code

### B1. The shape of a room

```csharp
public sealed class GameRoom
{
    private readonly OrderBook _book;
    private readonly Ledger _ledger;
    private readonly HiddenValueRound _round;
    private readonly Dictionary<string, Player> _players = [];
    private readonly Dictionary<long, OpenOrder> _openOrders = [];
    private readonly List<Trade> _tape = [];
    private Settlement? _settlement;
```
From [`GameRoom.cs` lines 23-31](../../src/Tradeground.Game/GameRoom.cs#L23-L31).

A room **owns** an order book (lesson 03), a ledger (who has what), the hidden round (the dice), the
players, its own copy of each player's open orders (for risk checks), and the tape (every trade). Like
the book, it's **not thread-safe**: the API gives it one worker (lesson 06).

```csharp
public GameRoom(GameMode mode, ulong seed)
{
    ArgumentNullException.ThrowIfNull(mode);
    Mode = mode;
    _book = new OrderBook(mode.Asset.Symbol, mode.MaxOrderQuantity);
    _ledger = new Ledger(mode.StartingCash);
    _round = new HiddenValueRound(mode.HiddenValue, seed);
}
```
From [`GameRoom.cs` lines 33-40](../../src/Tradeground.Game/GameRoom.cs#L33-L40).

Everything comes from the mode (data) plus a **seed** (a number that decides the dice). Same mode +
same seed = exactly the same round.

### B2. Joining: a unique name, a private clue, an account

```csharp
public Player Join(string traderId, string displayName)
{
    ...
    if (IsNameTaken(displayName))
    {
        throw new InvalidOperationException($"The name {displayName} is already taken in this room.");
    }

    var player = new Player(traderId, displayName, _round.NextPrivateClue());
    _ledger.Open(traderId);
    _players.Add(traderId, player);
    return player;
}
```
From [`GameRoom.cs` lines 68-87](../../src/Tradeground.Game/GameRoom.cs#L68-L87).

Each player gets the next private clue. The dice are handed out **round-robin** from a shuffled order,
so with more players than dice, some share a die:

```csharp
public Clue NextPrivateClue()
{
    var die = _privateOrder[_privateCluesGiven % _privateOrder.Count];
    _privateCluesGiven++;
    return MakeClue(die, _spec.PrivateClueTemplate);
}
```
From [`HiddenValueRound.cs` lines 54-59](../../src/Tradeground.Game/HiddenValueRound.cs#L54-L59).

### B3. The double-entry ledger: money never appears or disappears

**Plain English first.** Double-entry bookkeeping is how accountants have worked for 500 years: every
movement of money is written down **twice**, once as money leaving one account and once as money
arriving in another, for the **same amount**. So the total across all accounts can never change.

Think of a class of 4 students each starting with $10,000 of Monopoly money. If they only ever hand
money to each other, the class total is always $40,000. Nobody can print money.

**The code.**

```csharp
public void Apply(Trade trade)
{
    var notional = checked(trade.Price * trade.Quantity);
    var buyer = _accounts[trade.BuyerId];
    var seller = _accounts[trade.SellerId];

    buyer.Cash -= notional;
    buyer.Position += trade.Quantity;
    seller.Cash += notional;
    seller.Position -= trade.Quantity;
}
```
From [`Ledger.cs` lines 46-56](../../src/Tradeground.Game/Ledger.cs#L46-L56).

Four lines, two pairs:

- Cash: the buyer pays `price x quantity`, the seller receives exactly that.
- Contracts: the buyer gains `quantity`, the seller loses exactly that.

`notional` is the trade's total value. `checked` (lesson 02) throws instead of silently overflowing.

A **position** can go negative: that's **short selling**, selling contracts you don't own and
promising to settle later. In Market Maker that's allowed (up to the limit); a market maker often needs
to sell before it has bought.

Because every trade is balanced, two things are always true:

```csharp
/// <summary>Invariant: always equals StartingCash x number of accounts.</summary>
public long TotalCash => _accounts.Values.Sum(a => a.Cash);

/// <summary>Invariant: always zero. Every contract someone is long, someone else is short.</summary>
public long TotalPosition => _accounts.Values.Sum(a => a.Position);
```
From [`Ledger.cs` lines 26-30](../../src/Tradeground.Game/Ledger.cs#L26-L30).

An **invariant** is something that must be true at all times. These two are checked by a property test
after **every single step** of hundreds of random trading sessions:

```csharp
r.Ledger.TotalCash.ShouldBe(mode.StartingCash * Players.Length, "cash only moves between players");
r.Ledger.TotalPosition.ShouldBe(0, "every long contract has a matching short");
r.Ledger.Accounts.ShouldAllBe(a => Math.Abs(a.Position) <= mode.MaxPosition);
```
From [`GameRoomPropertyTests.cs` lines 17-19](../../tests/Tradeground.Game.Tests/GameRoomPropertyTests.cs#L17-L19).

Worked example, from a real test: Alice sells 5 at 30 to Bob, both start with 10,000.

| | Cash | Position |
|---|---|---|
| Alice | 10,000 + 150 = **10,150** | 0 - 5 = **-5** (short) |
| Bob | 10,000 - 150 = **9,850** | 0 + 5 = **+5** (long) |
| Total | 20,000 (unchanged) | 0 (unchanged) |

([`GameRoomTests.cs` lines 16-26](../../tests/Tradeground.Game.Tests/GameRoomTests.cs#L16-L26).)

### B4. Submitting an order: rules first, then the book, then the ledger

```csharp
public OrderResult Submit(OrderRequest request)
{
    ArgumentNullException.ThrowIfNull(request);

    if (Phase != RoomPhase.Trading)
    {
        return OrderResult.Rejected(0, "The round is over.");
    }

    if (!_players.ContainsKey(request.TraderId))
    {
        return OrderResult.Rejected(0, "Unknown player.");
    }

    if (CheckOrder(request) is { } orderRejection)
    {
        return OrderResult.Rejected(0, orderRejection);
    }

    var riskRejection = CheckRisk(request);
    if (riskRejection is not null)
    {
        return OrderResult.Rejected(0, riskRejection);
    }
```
From [`GameRoom.cs` lines 110-133](../../src/Tradeground.Game/GameRoom.cs#L110-L133).

Four gates before the order ever reaches the book: is the round still open, is this a real player, is
the order itself sensible (`CheckOrder`: a real side and type, a quantity from 1 to the mode's maximum,
and a limit price no higher than `MaxLimitPrice`, which is 1,000 times the most the contract can ever be
worth, so `price x quantity` can never overflow), and does the risk check pass. Rejections return an `OrderResult` with a reason. (Order id 0 means "never
reached the book", since the engine starts ids at 1.)

```csharp
    var result = _book.Submit(request);
    _tape.AddRange(result.Trades);

    foreach (var trade in result.Trades)
    {
        _ledger.Apply(trade);
        ReduceOpenOrder(trade.MakerOrderId, trade.Quantity);
    }

    foreach (var cancelledId in result.SelfTradeCancelledOrderIds)
    {
        _openOrders.Remove(cancelledId);
    }

    if (result.RestingQuantity > 0)
    {
        _openOrders[result.OrderId] = new OpenOrder(request.TraderId, request.Side, result.RestingQuantity);
    }

    return result;
}
```
From [`GameRoom.cs` lines 135-155](../../src/Tradeground.Game/GameRoom.cs#L135-L155).

After matching, the room updates **its own bookkeeping** to match what the engine did:

1. Add trades to the tape.
2. For each trade: move cash and contracts (ledger), and shrink the maker's open order.
3. Forget any of the trader's own orders the engine cancelled (self-trade prevention).
4. Remember whatever is now resting.

Why does the room keep its own copy of open orders at all? Because the **risk check** needs to know each
player's open orders by side, quickly, and the engine (rightly) doesn't know about risk.

### B5. Pre-trade risk: plan for the worst case

**Plain English first.** A bank won't let a trader send an order that **could** break their limit, even
if it probably won't fill. It assumes the worst: every open order fills.

Imagine your limit is 50 contracts. You already have two buy orders for 20 resting on the book. You
send a third for 20. Right now you own nothing. Is that fine? Only if none of them fill. If all three
fill, you'd own 60: over the limit. So the third must be rejected **before** it reaches the market.

**The code.**

```csharp
/// <summary>
/// Pre-trade risk check: assume every open order on this side fills. If that worst case
/// would break the position limit, reject before the order ever reaches the book.
/// </summary>
private string? CheckRisk(OrderRequest request)
{
    var position = _ledger.Get(request.TraderId).Position;
    var openSameSide = _openOrders.Values
        .Where(o => o.TraderId == request.TraderId && o.Side == request.Side)
        .Sum(o => o.Remaining);

    var worstCase = request.Side == Side.Buy
        ? position + openSameSide + request.Quantity
        : -position + openSameSide + request.Quantity;

    return worstCase > Mode.MaxPosition
        ? $"Position limit: this order could take you past {Mode.MaxPosition} {Mode.Asset.Unit}."
        : null;
}
```
From [`GameRoom.cs` lines 246-264](../../src/Tradeground.Game/GameRoom.cs#L246-L264).

- For a **buy**: worst case long = current position + all my open buys + this order.
- For a **sell**: worst case short = minus my position (being long gives room to sell) + all my open
  sells + this order.

Examples with a limit of 50:

| Position | Open buys | New order | Worst case | Result |
|---|---|---|---|---|
| 0 | 40 | buy 20 | 0 + 40 + 20 = 60 | rejected |
| 0 | 40 | buy 10 | 50 | allowed |
| +10 | 0 | sell 30 | -10 + 0 + 30 = 20 short | allowed |

Cancelling an order frees up capacity, because it leaves `_openOrders`. Both rules are tests:
[`GameRoomTests.cs` lines 28-51](../../tests/Tradeground.Game.Tests/GameRoomTests.cs#L28-L51).

### B6. Failing loudly if the bookkeeping drifts

The room's copy of open orders must always agree with the book. If it ever didn't, the risk checks would
be wrong. So when a player's open orders are read, the room cross-checks and **throws** on any
disagreement instead of returning bad data:

```csharp
public IReadOnlyList<Order> OpenOrdersFor(string traderId) =>
    _openOrders
        .Where(kv => kv.Value.TraderId == traderId)
        .Select(kv => _book.FindOrder(kv.Key) is { } order && order.Remaining == kv.Value.Remaining
            ? order
            : throw new InvalidOperationException($"Risk tracking is out of sync with the book for order {kv.Key}."))
        .OrderBy(o => o.Sequence)
        .ToList();
```
From [`GameRoom.cs` lines 101-108](../../src/Tradeground.Game/GameRoom.cs#L101-L108).

The property test calls this after every random step, so any drift would be caught.

### B7. Settlement: everyone closes at the true value, and it sums to zero

When the host ends the round:

```csharp
public Settlement Settle()
{
    if (_settlement is not null)
    {
        return _settlement;
    }

    Phase = RoomPhase.Settled;
    var trueValue = _round.TrueValue;

    // The contract has expired, so nothing can trade any more: cancel every resting order,
    // exactly as an exchange does at expiry. Leaving them would show a "live" book that isn't.
    foreach (var (orderId, open) in _openOrders)
    {
        _book.Cancel(orderId, open.TraderId);
    }

    _openOrders.Clear();
```
From [`GameRoom.cs` lines 176-193](../../src/Tradeground.Game/GameRoom.cs#L176-L193).

- Calling `Settle` twice returns the same result (it's **idempotent**). Safe if the host double-clicks.
- All resting orders are cancelled, like an exchange at expiry.

Then each player's **profit and loss** (P&L):

```
P&L  =  final cash  +  position x true value  -  starting cash
```

In words: what you have now (cash plus your contracts valued at the true value), minus what you started
with. A short position (negative) **costs** you `position x true value`, because you must hand back
contracts worth that much.

```csharp
var pnl = account.Cash + (account.Position * trueValue) - _ledger.StartingCash;
```
From [`GameRoom.cs` line 199](../../src/Tradeground.Game/GameRoom.cs#L199).

**Why the P&L of all players sums to exactly zero.** Add up everyone's P&L:

```
sum of P&L = (sum of cash) + trueValue x (sum of positions) - N x startingCash
           = (N x startingCash) + trueValue x 0 - N x startingCash
           = 0
```

The two ledger invariants make it zero. Trading is **zero-sum**: every point one player makes, another
player loses. (Real markets aren't exactly zero-sum because of fees and because the asset's value can
grow, but between two traders on one trade, it's the same idea.)

Continuing the example, with a true value of 40: Alice (short 5, cash 10,150) has
10,150 + (-5 x 40) - 10,000 = **-50**. Bob (long 5, cash 9,850) has 9,850 + 200 - 10,000 = **+50**.
Sum: 0. She sold at 30 something worth 40.

Players are ranked by P&L (ties broken by name), and the dice are revealed in the settlement, because
they're no longer secret.

### B8. Deterministic randomness: SplitMix64

**Plain English first.** Computers can't truly roll dice. They use a **pseudo-random number generator
(PRNG)**: a formula that turns a starting number (the **seed**) into a long sequence of numbers that
look random. Same seed, same sequence, every time.

That's useful: a round is fully decided by its mode and seed, so a test can use `seed: 42` and know
exactly what happens. A bug report with a seed can be replayed exactly.

**Why not use .NET's `System.Random`?** The code explains:

```csharp
/// <remarks>
/// System.Random's seeded output is not guaranteed to stay the same across .NET versions.
/// Daily Challenges and replays must produce the exact same market from the same seed,
/// so the algorithm is owned here instead.
/// </remarks>
public sealed class DeterministicRandom(ulong seed)
{
    private ulong _state = seed;

    public ulong NextUInt64()
    {
        var z = _state += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
```
From [`DeterministicRandom.cs` lines 6-21](../../src/Tradeground.Game/DeterministicRandom.cs#L6-L21).

(The comment mentions Daily Challenges and replays as the reason; those aren't built yet, but the same
guarantee is what makes the tests reproducible today.)

SplitMix64 adds a fixed big constant to its state, then scrambles the bits with shifts (`>>`), XORs
(`^`) and multiplications. You don't need to memorise the constants; they come from the published
algorithm, and a test pins the output to the reference values:

```csharp
// Golden values from the published SplitMix64 reference implementation with seed 0.
var random = new DeterministicRandom(0);

random.NextUInt64().ShouldBe(0xE220A8397B1DCDAFUL);
random.NextUInt64().ShouldBe(0x6E789E6AA1B965F4UL);
```
From [`DeterministicRandomTests.cs` lines 8-13](../../tests/Tradeground.Game.Tests/DeterministicRandomTests.cs#L8-L13).

**Rolling a die fairly: rejection sampling.**

```csharp
public int Next(int minInclusive, int maxExclusive)
{
    ...
    var range = (ulong)((long)maxExclusive - minInclusive);

    // Rejection sampling removes modulo bias.
    var limit = ulong.MaxValue - (ulong.MaxValue % range);
    ulong value;
    do
    {
        value = NextUInt64();
    }
    while (value >= limit);

    return (int)((long)minInclusive + (long)(value % range));
}
```
From [`DeterministicRandom.cs` lines 24-39](../../src/Tradeground.Game/DeterministicRandom.cs#L24-L39).

Why not just `value % 6`? Because 2^64 isn't divisible by 6, so a few small results would come up very
slightly more often (**modulo bias**). The fix: throw away the few values at the very top that make the
last "round" incomplete, and try again. With 64-bit numbers it almost never needs a second try.

**Shuffling: Fisher-Yates.**

```csharp
for (var i = items.Count - 1; i > 0; i--)
{
    var j = Next(0, i + 1);
    (items[i], items[j]) = (items[j], items[i]);
}
```
From [`DeterministicRandom.cs` lines 45-49](../../src/Tradeground.Game/DeterministicRandom.cs#L45-L49).

Walk from the end; swap each item with a random one at or before it. Every order is equally likely.
(The `(a, b) = (b, a)` line is a tuple swap.) Recognise this from LeetCode? It's "Shuffle an Array".

**Putting it together**, the round rolls the dice and shuffles who sees what:

```csharp
var random = new DeterministicRandom(seed);
_dice = new int[spec.DiceCount];
for (var i = 0; i < _dice.Length; i++)
{
    _dice[i] = random.Next(1, spec.DiceSides + 1);
}

_privateOrder = [.. Enumerable.Range(0, spec.DiceCount)];
random.Shuffle(_privateOrder);
_publicOrder = [.. Enumerable.Range(0, spec.DiceCount)];
random.Shuffle(_publicOrder);
```
From [`HiddenValueRound.cs` lines 25-35](../../src/Tradeground.Game/HiddenValueRound.cs#L25-L35).

**Important contrast.** SplitMix64 is **predictable by design**. It's for game outcomes. Anything that
must be **unguessable**, like room codes and secret keys, uses .NET's cryptographic generator
`RandomNumberGenerator` instead (lesson 06). Mixing those up would be a security bug.

Where does the seed come from? The API either uses one the caller sent (`CreateRoomRequest.Seed`, handy
for tests) or picks a random one ([`RoomEndpoints.cs` line 56](../../src/Tradeground.Api/Endpoints/RoomEndpoints.cs#L56)).

---

## Your turn

### Exercise 1: Test that short selling stops at the limit

In [`GameRoomTests.cs`](../../tests/Tradeground.Game.Tests/GameRoomTests.cs), add a test: Alice (flat,
limit 50, max order 20) places three **sell** limit orders of 20 at 40. The first two rest, the third is
rejected. Then Bob buys 20 at market from her. Can Alice now place another sell of 20?

<details><summary>Hint</summary>

After Bob's buy, Alice's position is -20 and her open sells are 20. Worst case for a new sell of 20 is
-(-20) + 20 + 20 = 60 > 50, so it's still **rejected**. Filling an order doesn't free capacity on that
side; only cancelling (or buying back) does. Write the test to assert exactly that.
</details>

### Exercise 2: Break the risk check

Change `CheckRisk` so it ignores open orders (delete `+ openSameSide` from both lines). Run
`dotnet test tests/Tradeground.Game.Tests`. Which example test fails? Does the property test find a
random session that breaks the position limit? Undo with `git checkout -- src/Tradeground.Game`.

<details><summary>Hint</summary>

`Risk_check_counts_open_orders_not_just_the_current_position` and `Cancelling_frees_up_risk_capacity`
fail. Surprise: the property test (which checks `Math.Abs(a.Position) <= mode.MaxPosition` after every
step) will most likely still pass. Its random sessions spread orders across four players and both
sides, so one player rarely piles up more than 50 on one side. Lesson: random tests are only as good as
the situations they happen to generate, which is why the important rules also get a targeted example
test. (Bonus: can you change the property test's generator so it does catch the bug?)
</details>

### Exercise 3: Fair value by hand, then check with code

Ten Dice. You see die #2 = 5. News reveals die #6 = 2 and die #9 = 6.

1. What's your fair value?
2. What's the lowest and highest the contract could still be worth?
3. Check your answer with a test in `tests/Tradeground.Web.Tests` using `FairValue.Of` (look at the
   existing `FairValue` tests in [`WebTests.cs`](../../tests/Tradeground.Web.Tests/WebTests.cs) for how
   to build a `ModeSummary`).

<details><summary>Answer</summary>

Known sum = 5 + 2 + 6 = 13, unknown dice = 7.
1. Fair value = 13 + 7 x 3.5 = 13 + 24.5 = **37.5**.
2. Lowest = 13 + 7 x 1 = **20**. Highest = 13 + 7 x 6 = **55**.
</details>

---

## Check yourself

1. A booth buys at 1.05 and sells at 1.15. What's the spread, and how does the booth make money?
2. Ten Dice, no information at all. What's the fair value, and why?
3. In `Ledger.Apply`, why is total cash across all accounts always the same?
4. Your limit is 50, you're long 30 and have open buy orders for 15. Can you send a buy for 10?
5. Why does the sum of everyone's P&L at settlement always equal zero?

<details><summary>Answers</summary>

1. 0.10. It buys from some customers at the bid and sells to others at the ask, earning the gap without
   needing to predict the price.
2. 35: each die averages 3.5 and there are ten of them.
3. Every trade subtracts `price x quantity` from the buyer and adds exactly the same amount to the
   seller. Money only moves between accounts.
4. No. Worst case is 30 + 15 + 10 = 55 > 50.
5. Total cash is always N x starting cash and total position is always 0, so
   sum(P&L) = N x start + trueValue x 0 - N x start = 0.
</details>

---

## Interview questions

**"What does a market maker do, and how does it make money?"**

> "A market maker continuously quotes a bid and an ask and earns the spread when it buys from one person
> and sells to another. The risks are inventory, holding a position when the price moves, and adverse
> selection, trading with people who know more. My Market Maker game teaches this: the contract settles
> at the sum of ten hidden dice, each player privately sees one, and you have to quote around your fair
> value and adjust when other people's trades suggest they know something."

**"How do you calculate fair value in your dice game?"**

> "Expected value: the dice you know, plus the average of the ones you don't, times the value per pip.
> With no information, ten six-sided dice average 35. If I see a 6, it's 6 plus nine times 3.5, which is
> 37.5. The browser computes it from public information and the player's own clue only, so no hidden
> dice ever leave the server."

**"How do you make sure money is never created or lost?"**

> "A double-entry ledger. Every trade debits the buyer's cash and credits the seller's by exactly price
> times quantity, and moves contracts the opposite way. So total cash always equals starting cash times
> the number of players and total position is always zero. FsCheck runs hundreds of random trading
> sessions and checks those invariants after every single step, plus that settlement P&L sums to zero."

**"What's a pre-trade risk check?"**

> "A check before the order reaches the market that assumes the worst case: every open order on that side
> fills. If that could take the player past their position limit, it's rejected with a reason. The room
> tracks open orders itself for that, and cross-checks against the book whenever it reads them; if they
> ever disagree it throws, because silently wrong risk numbers are worse than an error."

**"Why did you write your own random number generator?"**

> "For reproducibility, not security. `System.Random` doesn't guarantee the same sequence for a seed
> across .NET versions, and I want a round to be fully determined by its mode and seed, so tests are
> repeatable. SplitMix64 is tiny and well known; a test pins its output to the published reference values,
> and I use rejection sampling to avoid modulo bias and Fisher-Yates to shuffle. For secrets like room
> codes and keys I use the cryptographic `RandomNumberGenerator`, because a seeded PRNG is predictable."

---

## Words to know

| Word | Meaning |
|---|---|
| **Market maker** | Someone who always quotes both a bid and an ask and earns the spread. |
| **Fair value** | The best estimate of what something is really worth. |
| **Expected value** | The average outcome if you could repeat the situation many times. |
| **Inventory risk** | Losing money on a position you're stuck holding. |
| **Adverse selection** | Trading most with the people who know more than you. |
| **Price discovery** | The market price moving towards the truth as information spreads through trades. |
| **Position** | How many contracts you hold: positive = long, negative = short. |
| **Short selling** | Selling what you don't own, to settle later. |
| **Notional** | A trade's total value: price x quantity. |
| **Double-entry** | Every movement recorded as a matching debit and credit. |
| **Invariant** | Something that must always be true (total cash constant). |
| **Pre-trade risk** | Checking an order against limits before it reaches the market. |
| **Settlement** | Closing every position at the final value. |
| **P&L** | Profit and loss. |
| **Zero-sum** | Every gain is exactly matched by someone else's loss. |
| **Idempotent** | Doing it twice has the same effect as doing it once. |
| **Seed / PRNG** | The start number for a pseudo-random generator; same seed, same sequence. |
| **Modulo bias** | Some results coming up slightly more often because of `%` on an uneven range. |

---

Previous: [Lesson 03: The matching engine](03-matching-engine.md) | Next: [Lesson 05: Trade Through History](05-trade-through-history.md)
