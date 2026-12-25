# Lesson 02: C# essentials (only the C# this repo uses)

> Time: about 30 minutes. Read one section, then look at the real file it links to. Don't try to
> memorise everything in one go; come back to this page as a reference while you do the other lessons.

## In one sentence

C# is like a stricter JavaScript that checks types before the program runs, and this lesson teaches
the thirteen C# features Tradeground actually uses, each with a real snippet and the JavaScript you
already know.

---

## How to read this lesson

Every section has the same four parts:

1. **Plain English**: what the feature is for.
2. **In Tradeground**: a real snippet with a link.
3. **In JavaScript**: the closest thing you already know.
4. **Watch out**: the one mistake people make.

The big mindset change from JavaScript: **C# checks types when you build, not when you run.** If you
pass a `string` where a `long` is expected, the build fails before anyone plays. Tradeground goes
further: [`Directory.Build.props`](../../Directory.Build.props) turns every warning into an error.

```xml
<Nullable>enable</Nullable>
<!-- A warning today is a bug tomorrow: the build fails on any compiler warning. -->
<TreatWarningsAsErrors>true</TreatWarningsAsErrors>
```

---

## 1. Types: `long`, `int`, `decimal`, `string`, `bool`, `var`

**Plain English.** Every value has a type, and the type never changes. The common ones here:

| C# type | What it holds | Used for in Tradeground |
|---|---|---|
| `int` | whole number up to about 2.1 billion | counts, candle indexes |
| `long` | whole number up to about 9.2 quintillion | **all money, prices, quantities** |
| `ulong` | non-negative `long`, twice as big | random seeds |
| `decimal` | exact decimal number | percentages for display only |
| `string` | text | ids, names, keys |
| `bool` | true / false | flags |

`var` just means "compiler, work out the type for me". It is **still a fixed type**, not a JavaScript
`let` that can hold anything.

**In Tradeground.**

```csharp
var orderId = _nextOrderId++;   // orderId is a long, because _nextOrderId is a long
var trades = new List<Trade>(); // trades is a List<Trade>
```
From [`OrderBook.cs` lines 47 and 54](../../src/Tradeground.Engine/OrderBook.cs#L47-L54).

**In JavaScript.** JavaScript has one `number` type (a 64-bit float). `0.1 + 0.2` gives
`0.30000000000000004`. That is why Tradeground stores money as whole cents in a `long`, never a float.
Lesson 03 explains why in detail.

**Watch out.** `var x = 5;` makes an `int`. If you later need a `long`, write `long x = 5;` or `5L`.

---

## 2. Records

**Plain English.** A `record` is a class designed to **hold data**. In one line you get a constructor,
read-only properties, a nice `ToString()`, and **value equality** (two records with the same values are
equal).

**In Tradeground.**

```csharp
public sealed record OrderRequest(string TraderId, Side Side, OrderType Type, long Quantity, long? LimitPrice = null)
{
    public static OrderRequest Limit(string traderId, Side side, long price, long quantity) =>
        new(traderId, side, OrderType.Limit, quantity, price);

    public static OrderRequest Market(string traderId, Side side, long quantity) =>
        new(traderId, side, OrderType.Market, quantity);
}
```
From [`Orders.cs` lines 40-47](../../src/Tradeground.Engine/Orders.cs#L40-L47).

The first line alone creates a type with five properties and a constructor. The two `static` methods
are **factory methods**: `OrderRequest.Limit("alice", Side.Buy, 50, 10)` reads better than remembering
which argument is which.

`sealed` means nobody can inherit from it. Tradeground seals nearly every class: it is faster and stops
surprise subclasses.

**Changing a record: the `with` expression.** Records are immutable, so you make a copy with one thing
changed:

```csharp
_openOrders[orderId] = open with { Remaining = remaining };
```
From [`GameRoom.cs` line 280](../../src/Tradeground.Game/GameRoom.cs#L280).

**In JavaScript.**

```js
const order = Object.freeze({ traderId: "alice", side: "Buy", type: "Limit", quantity: 10, limitPrice: 50 });
const changed = { ...order, quantity: 5 };   // C#: order with { Quantity = 5 }
```

The difference: in JavaScript, two objects with the same fields are **not** `===`. Two C# records with
the same values **are** `==`.

**Watch out.** Records are perfect for messages (everything in `Tradeground.Contracts` is a record).
They are a poor fit for things that change a lot, like a resting order whose remaining quantity drops
on every fill. That is next.

---

## 3. Classes vs records vs structs

**Plain English.**

- **class**: a thing with an identity that changes over time. Passed around by **reference** (everyone
  holding it sees the same object).
- **record**: a class meant for data, with value equality and `with`.
- **struct**: a small value that is **copied** when you pass it. No separate heap allocation.
  `readonly record struct` = a small, immutable, copied value with value equality.

**In Tradeground, all three side by side:**

```csharp
/// <summary>An order resting on the book, waiting to be matched.</summary>
public sealed class Order
{
    ...
    public long Remaining { get; internal set; }
```
From [`Orders.cs` lines 49-68](../../src/Tradeground.Engine/Orders.cs#L49-L68). A **class**, because
`Remaining` goes down as the order fills and the book must see the same object everywhere.

```csharp
public readonly record struct Trade(
    long Sequence,
    long Price,
    long Quantity,
    ...
```
From [`Orders.cs` lines 78-86](../../src/Tradeground.Engine/Orders.cs#L78-L86). A **readonly record
struct**, because a trade is a small fact that never changes once it happened, and the engine makes a
lot of them. Structs avoid a separate allocation per trade (less work for the garbage collector).

`Candle` ([`Candle.cs` line 7](../../src/Tradeground.Game/Charts/Candle.cs#L7)), `DepthLevel`
([`Orders.cs` line 104](../../src/Tradeground.Engine/Orders.cs#L104)) and `CostBasis`
([`CostBasis.cs` line 14](../../src/Tradeground.Game/History/CostBasis.cs#L14)) are record structs for
the same reason.

**In JavaScript.** Every object is a reference, like a C# class. There is no struct. Numbers and
strings behave a bit like structs (copied by value).

**Watch out.** Copying a big struct is slow, so structs should stay small (a handful of fields).

---

## 4. Nullable reference types: `?`, `!`, `??`

**Plain English.** `null` means "no value". In JavaScript any variable can be `null` or `undefined` and
you find out at runtime ("cannot read properties of undefined"). With `<Nullable>enable</Nullable>`, C#
makes you **say in the type** whether something may be null:

- `string` = never null.
- `string?` = may be null. The compiler makes you check before using it.
- `long?` = a number that may be missing.

**In Tradeground.**

```csharp
public sealed record OrderResult(
    long OrderId,
    OrderStatus Status,
    ...
    string? RejectReason)
```
From [`Orders.cs` lines 91-98](../../src/Tradeground.Engine/Orders.cs#L91-L98). Only rejected orders
have a reason, so it is `string?`. Market orders have no price, so `LimitPrice` is `long?`.

Three helper operators you will see:

```csharp
// "is null": checking for missing
OrderType.Limit when request.LimitPrice is null or <= 0 => "Limit orders need a positive limit price.",

// "!": "trust me, compiler, this is not null here" (we already validated it)
request.LimitPrice!.Value

// "?? throw": "use this, or if it's null, throw"
using var stream = assembly.GetManifestResourceStream(name)
    ?? throw new InvalidOperationException($"Missing resource {name}.");
```
From [`OrderBook.cs` line 217](../../src/Tradeground.Engine/OrderBook.cs#L217),
[`OrderBook.cs` line 62](../../src/Tradeground.Engine/OrderBook.cs#L62) and
[`ModeCatalog.cs` lines 48-49](../../src/Tradeground.Game/ModeCatalog.cs#L48-L49).

**In JavaScript.** TypeScript's `string | null` and the `!` non-null assertion are the same idea.
`??` is the same operator as JavaScript's nullish coalescing.

**Watch out.** `!` silences the compiler but does not check anything. Use it only right after you have
proved the value exists, like the engine does after `Validate`.

---

## 5. Properties

**Plain English.** A property looks like a field from outside (`order.Remaining`) but can control who
reads and who writes it.

**In Tradeground.**

```csharp
public long Id { get; }                        // set once in the constructor, then read-only
public long Remaining { get; internal set; }   // anyone reads; only this project can change it
```
From [`Orders.cs` lines 63-68](../../src/Tradeground.Engine/Orders.cs#L63-L68).

`internal` means "only code inside the same project (assembly)". So the engine can reduce `Remaining`,
but the API, which uses the engine, can only read it. The engine protects its own data.

```csharp
public RoomPhase Phase { get; private set; } = RoomPhase.Trading;   // starts as Trading; only GameRoom changes it
```
From [`GameRoom.cs` line 57](../../src/Tradeground.Game/GameRoom.cs#L57).

**Computed properties** use `=>` and work something out every time you read them:

```csharp
public long? BestBid => _bids.Count > 0 ? _bids.Keys.First() : null;
public int OpenOrderCount => _ordersById.Count;
```
From [`OrderBook.cs` lines 38-40](../../src/Tradeground.Engine/OrderBook.cs#L38-L40).

**In JavaScript.**

```js
class OrderBook {
  get bestBid() { return this.bids.size > 0 ? [...this.bids.keys()][0] : null; }
}
```

**Watch out.** A computed property runs code on every read. Keep them cheap.

---

## 6. LINQ

**Plain English.** LINQ is C#'s version of JavaScript array methods. Same ideas, different names:

| JavaScript | C# LINQ |
|---|---|
| `.map(x => ...)` | `.Select(x => ...)` |
| `.filter(x => ...)` | `.Where(x => ...)` |
| `.sort((a,b) => ...)` | `.OrderBy(x => ...)` / `.OrderByDescending(...)` / `.ThenBy(...)` |
| `.reduce((s,x) => s + x, 0)` | `.Sum(x => ...)` |
| `.some(...)` | `.Any(...)` |
| `.slice(0, n)` | `.Take(n)` |
| `.find(...)` | `.FirstOrDefault(...)` |
| `.map((x, i) => ...)` | `.Select((x, i) => ...)` |

**In Tradeground.** Ranking players at the end of a Market Maker round:

```csharp
var ranked = _players.Values
    .Select(p =>
    {
        var account = _ledger.Get(p.TraderId);
        var pnl = account.Cash + (account.Position * trueValue) - _ledger.StartingCash;
        return (Player: p, Account: account, Pnl: pnl);
    })
    .OrderByDescending(x => x.Pnl)
    .ThenBy(x => x.Player.DisplayName, StringComparer.Ordinal)
    .Select((x, i) => new PlayerResult(i + 1, x.Player.DisplayName, x.Account.Cash, x.Account.Position, x.Pnl))
    .ToList();
```
From [`GameRoom.cs` lines 195-205](../../src/Tradeground.Game/GameRoom.cs#L195-L205).

Read it top to bottom: for each player work out profit, sort by profit (highest first), break ties by
name, number them 1, 2, 3, and make a list.

`(Player: p, Account: account, Pnl: pnl)` is a **tuple**: a quick unnamed bundle of values, like
returning `{ player, account, pnl }` in JavaScript.

**In JavaScript.**

```js
const ranked = players
  .map(p => ({ p, pnl: cash(p) + pos(p) * trueValue - startingCash }))
  .sort((a, b) => b.pnl - a.pnl || a.p.name.localeCompare(b.p.name))
  .map((x, i) => ({ rank: i + 1, name: x.p.name, pnl: x.pnl }));
```

**Watch out.** LINQ is **lazy**: nothing runs until you loop over it or call `.ToList()`. Tradeground
calls `.ToList()` when it wants a fixed snapshot of the results.

---

## 7. `async`, `await` and `Task`

**Plain English.** Some things take time: waiting for the network, the database, or a room's worker.
Instead of blocking a thread while waiting, C# returns a `Task` (a promise of a future result) and you
`await` it.

**In Tradeground.** An endpoint that waits for a room's worker, then pushes live updates:

```csharp
private static async Task<IResult> PlaceOrder(...)
{
    ...
    var outcome = await room.Ask(r => r.IsPlayer(traderKey)
        ? (Result: r.Submit(order), Snapshot: r.Snapshot())
        : default((OrderResult Result, BookSnapshot Snapshot)?));
    ...
    await group.SendAsync(MarketEvents.BookUpdated, o.Snapshot);
    ...
    return Results.Ok(o.Result.ToResponse());
}
```
From [`RoomEndpoints.cs` lines 182-228](../../src/Tradeground.Api/Endpoints/RoomEndpoints.cs#L182-L228).

`Task<IResult>` = "a promise that will eventually hold an `IResult`" (the HTTP response).

**Making your own Task.** The actor creates a Task by hand and completes it later, from another
thread, with `TaskCompletionSource`:

```csharp
var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
...
completion.SetResult(work(_room));   // later, on the worker
...
return completion.Task;              // now, to the caller
```
From [`RoomActor.cs` lines 45-64](../../src/Tradeground.Api/Rooms/RoomActor.cs#L45-L64).

**In JavaScript.**

| JavaScript | C# |
|---|---|
| `Promise<T>` | `Task<T>` |
| `async function f()` | `async Task<T> F()` |
| `await p` | `await t` |
| `new Promise((resolve, reject) => ...)` | `new TaskCompletionSource<T>()` with `SetResult` / `SetException` |
| `Promise.resolve()` | `Task.CompletedTask` |

The big difference: JavaScript has one thread. C# has many. When an `await` finishes, the code after it
may continue on a **different thread**. That is why lesson 06 needs the actor model.

**Watch out.** Never call `.Result` or `.Wait()` on a Task in server code; it blocks a thread. Always
`await`.

---

## 8. Generics: `Actor<TRoom>`

**Plain English.** A generic type has a **type parameter**, a blank to fill in later. `List<Trade>` is
"a list, and the blank is filled with `Trade`". You write the code once and reuse it for many types.

**In Tradeground.** Market Maker rooms and Trade Through History rooms need the exact same "one worker
per room" machinery. So it is written once, generic over the room type:

```csharp
public class Actor<TRoom> : IAsyncDisposable
    where TRoom : class
{
    private readonly TRoom _room;
    ...
    public Task<T> Ask<T>(Func<TRoom, T> work)
```
From [`RoomActor.cs` lines 21-43](../../src/Tradeground.Api/Rooms/RoomActor.cs#L21-L43).

- `TRoom` is the blank. `where TRoom : class` is a **constraint**: TRoom must be a class.
- `Ask<T>` is a **generic method** with its own blank `T`: whatever your work returns.
- `Func<TRoom, T>` is the type of a function that takes a `TRoom` and returns a `T`.

Then each game fills in the blank:

```csharp
public sealed class RoomActor : Actor<GameRoom>                // Market Maker
public sealed class HistoryRoomActor : Actor<HistoryRoom>      // Trade Through History
```
From [`RoomActor.cs` line 92](../../src/Tradeground.Api/Rooms/RoomActor.cs#L92) and
[`HistoryRoomActor.cs` line 17](../../src/Tradeground.Api/History/HistoryRoomActor.cs#L17).

Another one, in the browser: `ApiResult<T>` wraps any API response with "ok or error"
([`TradegroundApi.cs` line 12](../../src/Tradeground.Web/Services/TradegroundApi.cs#L12)).

**In JavaScript.** Plain JavaScript doesn't need generics (no types). TypeScript has them with the same
`<T>` syntax: `function ask<T>(work: (room: TRoom) => T): Promise<T>`.

**Watch out.** The concurrency code is tested once and both games get it. That is the real reason to
use generics here, and a great interview point.

---

## 9. Collections: `Dictionary`, `SortedDictionary`, `LinkedList`, `ConcurrentDictionary`

**Plain English.**

| C# | Like JavaScript | Lookup | Ordered? |
|---|---|---|---|
| `List<T>` | `Array` | by index O(1) | in insertion order |
| `Dictionary<K,V>` | `Map` | by key O(1) average | no |
| `SortedDictionary<K,V>` | no built-in equivalent | by key O(log n) | **sorted by key** |
| `LinkedList<T>` | no built-in equivalent | walk the chain | in insertion order, O(1) remove of a known node |
| `ConcurrentDictionary<K,V>` | no equivalent (JS is single-threaded) | O(1) average | no, but safe for many threads |

**In Tradeground.** The order book uses three at once:

```csharp
private readonly SortedDictionary<long, PriceLevel> _bids = new(Comparer<long>.Create((a, b) => b.CompareTo(a)));
private readonly SortedDictionary<long, PriceLevel> _asks = new();
private readonly Dictionary<long, LinkedListNode<Order>> _ordersById = [];
```
From [`OrderBook.cs` lines 21-23](../../src/Tradeground.Engine/OrderBook.cs#L21-L23).

- Asks are sorted lowest price first (the default).
- Bids use a custom comparer `b.CompareTo(a)` (reversed), so the **highest** price comes first.
- Each price level holds a `LinkedList<Order>` in arrival order.
- `_ordersById` jumps straight from an order id to its node in a linked list.

Lesson 03 explains why each choice was made, with Big-O.

The room registries use `ConcurrentDictionary`, because many web requests look up rooms at the same
time on different threads:

```csharp
private readonly ConcurrentDictionary<string, RoomActor> _rooms = new(StringComparer.OrdinalIgnoreCase);
```
From [`RoomRegistry.cs` line 34](../../src/Tradeground.Api/Rooms/RoomRegistry.cs#L34).
`StringComparer.OrdinalIgnoreCase` makes room code "abc123" find room "ABC123".

**`[]` and `[.. x]`** are **collection expressions**: `[]` is an empty collection, `[.. _dice]` copies
`_dice` into a new one (like JavaScript's `[...dice]`).

**Watch out.** A normal `Dictionary` is **not** safe if two threads change it at once. Inside a room,
only one worker ever touches the room's dictionaries, so they are fine. Shared across requests, use
`ConcurrentDictionary`.

---

## 10. Pattern matching and switch expressions

**Plain English.** Pattern matching asks "does this value have this shape?" and can pull pieces out at
the same time. A switch expression picks a result based on patterns. It replaces long `if / else if`
chains.

**In Tradeground, five patterns you'll meet:**

**a) "Is it not null? Then call it `node`":**

```csharp
while (remaining > 0 && level.Orders.First is { } node)
```
From [`OrderBook.cs` line 123](../../src/Tradeground.Engine/OrderBook.cs#L123). `{ }` means "any
non-null object". If it matches, the value is stored in `node`.

**b) A switch expression with guards (`when`):**

```csharp
return request.Type switch
{
    OrderType.Limit when request.LimitPrice is null or <= 0 => "Limit orders need a positive limit price.",
    OrderType.Market when request.LimitPrice is not null => "Market orders must not have a limit price.",
    _ => null,
};
```
From [`OrderBook.cs` lines 215-220](../../src/Tradeground.Engine/OrderBook.cs#L215-L220). `_` is
"anything else", like `default:`.

**c) Relational patterns:**

```csharp
Direction? actual = end.CompareTo(Moment.PriceNow) switch
{
    > 0 => Direction.Up,
    < 0 => Direction.Down,
    _ => null,
};
```
From [`ChartRound.cs` lines 69-74](../../src/Tradeground.Game/Charts/ChartRound.cs#L69-L74).

**d) Property patterns:** "is a seat that is not a bot and has a user id":

```csharp
.Where(r => r.Seat is { IsBot: false, UserId: not null })
```
From [`HistoryTicker.cs` line 123](../../src/Tradeground.Api/History/HistoryTicker.cs#L123).

**e) Test and capture in one go:**

```csharp
case BotMove.BuyAll when AffordableBuy(id) is > 0 and var units:
    var bought = Submit(OrderRequest.Market(id, Side.Buy, units));
```
From [`HistoryRoom.cs` lines 527-528](../../src/Tradeground.Game/History/HistoryRoom.cs#L527-L528).
"If the bot wants to buy all, and it can afford more than 0 units, call that number `units`."

**In JavaScript.** Closest is destructuring plus `if`s, or a `switch(true)` trick. There is no real
equivalent; this is one of C#'s nicest features.

**Watch out.** A switch expression must cover every case, or the compiler warns (and here, warnings
fail the build). That is why many end with `_ => throw new ArgumentOutOfRangeException(...)`.

---

## 11. Extension methods

**Plain English.** An extension method lets you add a method to a type you don't own, as if it were
built in. It's a `static` method in a `static` class whose first parameter has `this` in front.

**In Tradeground.** Turning a game object into a wire shape:

```csharp
public static class ContractMapping
{
    public static ModeSummary ToSummary(this GameMode mode) => new(
        mode.Id,
        mode.Name,
        ...
```
From [`ContractMapping.cs` lines 13-17](../../src/Tradeground.Api/Endpoints/ContractMapping.cs#L13-L17).

Now anywhere in the API you can write `mode.ToSummary()`, even though `GameMode` lives in the Game
project and knows nothing about Contracts. The Game stays clean; the API owns the mapping.

The same trick organises `Program.cs`. Each feature adds its own endpoints with one line:

```csharp
app.MapRoomEndpoints();
app.MapChartEndpoints();
app.MapAccountEndpoints();
app.MapHistoryEndpoints();
```
From [`Program.cs` lines 91-94](../../src/Tradeground.Api/Program.cs#L91-L94), defined like
`public static IEndpointRouteBuilder MapRoomEndpoints(this IEndpointRouteBuilder app)`
([`RoomEndpoints.cs` line 27](../../src/Tradeground.Api/Endpoints/RoomEndpoints.cs#L27)).

LINQ itself is made of extension methods: `.Where` and `.Select` are added to every collection this way.

**In JavaScript.** Like adding to a prototype (`Array.prototype.sum = ...`), but safe: it doesn't change
the type for everyone, it's only visible where you import the namespace.

**Watch out.** It's just a static method call in disguise. It can't see private members.

---

## 12. Dependency injection (DI)

**Plain English.** Instead of each class creating the things it needs with `new`, you **register**
them once at startup, and ASP.NET Core **hands them in** when needed. Like a restaurant kitchen: the
chef doesn't grow vegetables, the supplier delivers them.

Why bother? Tests can swap a real thing for a fake one (a fake clock, a fake database) without changing
the code that uses it.

**In Tradeground.** Registering services at startup:

```csharp
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(_ => ModeCatalog.LoadBuiltIn());
builder.Services.AddSingleton<RoomRegistry>();
...
builder.Services.AddSingleton<IGameRecords, NoGameRecords>();
```
From [`Program.cs` lines 24-33](../../src/Tradeground.Api/Program.cs#L24-L33).

`AddSingleton` = one shared instance for the whole app. `AddSingleton<IGameRecords, NoGameRecords>()`
= "when someone asks for an `IGameRecords`, give them a `NoGameRecords`".

**Receiving services.** An endpoint just lists what it needs as parameters:

```csharp
private static IResult CreateRoom(
    CreateRoomRequest request,
    HttpContext http,
    ModeCatalog modes,
    RoomRegistry registry,
    IHostEnvironment environment)
```
From [`RoomEndpoints.cs` lines 49-54](../../src/Tradeground.Api/Endpoints/RoomEndpoints.cs#L49-L54).
ASP.NET Core sees `CreateRoomRequest` is the JSON body, `HttpContext` is the current request, and
`ModeCatalog`, `RoomRegistry` and `IHostEnvironment` are registered services, and fills them all in.

Classes receive services through their constructor:

```csharp
public sealed class RoomRegistry(TimeProvider time)
```
From [`RoomRegistry.cs` line 19](../../src/Tradeground.Api/Rooms/RoomRegistry.cs#L19).

**The pay-off, in a test.** The integration tests replace the real clock and the real records store:

```csharp
services.AddSingleton<TimeProvider>(Clock);        // a FakeTimeProvider
services.AddSingleton<IGameRecords>(Records);      // records saves into a list
```
From [`HistoryApiTests.cs` lines 39-40](../../tests/Tradeground.Api.Tests/HistoryApiTests.cs#L39-L40).
Now a six-minute game plays instantly. Nothing in the app had to change.

**In JavaScript.** Express has no built-in DI; people pass things as function arguments or import
modules. React Context is the closest feeling: a provider at the top, consumers below ask for it.

**Watch out.** Lifetimes matter. A singleton must not hold on to something that's meant to live for one
request (like an EF Core `DbContext`). Lesson 08 shows how `EfGameRecords` handles that.

---

## 13. Primary constructors

**Plain English.** A short way to write a constructor: put the parameters right after the class name.
They are available everywhere inside the class.

**In Tradeground.**

```csharp
public sealed class Ledger(long startingCash)
{
    private readonly Dictionary<string, Account> _accounts = [];

    public long StartingCash { get; } = startingCash;
```
From [`Ledger.cs` lines 18-22](../../src/Tradeground.Game/Ledger.cs#L18-L22).

This is the same as the long form:

```csharp
public sealed class Ledger
{
    public Ledger(long startingCash) { StartingCash = startingCash; }
    public long StartingCash { get; }
}
```

Primary constructors are especially common for DI, where a class just receives its services:

```csharp
public sealed class MarketHub(RoomRegistry rooms, HistoryRoomRegistry historyRooms, TimeProvider time) : Hub
```
From [`MarketHub.cs` line 13](../../src/Tradeground.Api/Hubs/MarketHub.cs#L13).

**In JavaScript.**

```js
class Ledger {
  constructor(startingCash) { this.startingCash = startingCash; }
}
```

**Watch out.** Primary constructor parameters on a class are not properties by themselves. To expose
one, copy it into a property, like `StartingCash` above. (On a `record`, they do become properties.)

---

## 14. `checked` arithmetic

**Plain English.** A `long` has a maximum (about 9.2 quintillion). By default, going past it **wraps
around** silently to a huge negative number. For money that would be a disaster: a giant purchase could
suddenly look like a huge refund. `checked(...)` makes C# **throw an `OverflowException`** instead.

**In Tradeground.**

```csharp
public void Apply(Trade trade)
{
    var notional = checked(trade.Price * trade.Quantity);
```
From [`Ledger.cs` lines 46-48](../../src/Tradeground.Game/Ledger.cs#L46-L48). Price times quantity is
the one multiplication that could get huge, so it's checked.

Also in the price index maths and the cost of a limit order:

```csharp
return checked(((2 * price * Start) + startPrice) / (2 * startPrice));
var cost = checked(request.LimitPrice!.Value * request.Quantity);
```
From [`PriceIndex.cs` line 26](../../src/Tradeground.Game/History/PriceIndex.cs#L26) and
[`HistoryRoom.cs` line 584](../../src/Tradeground.Game/History/HistoryRoom.cs#L584).

**In JavaScript.** Numbers don't wrap; they lose precision past `Number.MAX_SAFE_INTEGER`
(9,007,199,254,740,991) and silently give wrong answers. `BigInt` avoids that.

**Watch out.** A crash is better than wrong money. "Fail loudly" is a theme you'll see across the repo.

---

## Bonus: three small things you'll see everywhere

- **Lambdas**: `x => x.Pnl` is JavaScript's `x => x.pnl`. Same arrow, same idea.
- **String interpolation**: `$"Quantity must be at most {MaxOrderQuantity}."` is JavaScript's
  `` `Quantity must be at most ${max}.` ``.
- **Expression-bodied members**: `public int OpenOrderCount => _ordersById.Count;` is a one-line
  method or property, like an arrow function with no braces.

---

## Your turn

### Exercise 1: Records have value equality

Add this test to `tests/Tradeground.Engine.Tests/OrderBookTests.cs` and run
`dotnet test tests/Tradeground.Engine.Tests`:

```csharp
[Fact]
public void Two_order_requests_with_the_same_values_are_equal()
{
    var a = OrderRequest.Limit("alice", Side.Buy, price: 50, quantity: 10);
    var b = OrderRequest.Limit("alice", Side.Buy, price: 50, quantity: 10);

    a.ShouldBe(b);
    (a == b).ShouldBeTrue();
    (a with { Quantity = 5 }).ShouldNotBe(b);
}
```

Then predict: would two `Order` objects (a class, not a record) with the same values be equal? Why not?

<details><summary>Hint</summary>

Classes compare by reference: two separate objects are different even if every field matches.
`Order`'s constructor is `internal`, so normally only the engine can create one. The Engine test
project is the exception: [`Tradeground.Engine.csproj`](../../src/Tradeground.Engine/Tradeground.Engine.csproj)
has `<InternalsVisibleTo Include="Tradeground.Engine.Tests" />`. So you can try it:
`new Order(1, "a", Side.Buy, 50, 10, 1)` twice, and check they are **not** equal.
</details>

### Exercise 2: See `checked` save you

In the same test file, add:

```csharp
[Fact]
public void Checked_multiplication_throws_instead_of_wrapping()
{
    long price = long.MaxValue / 2;
    Should.Throw<OverflowException>(() => checked(price * 3));
    unchecked(price * 3).ShouldBeLessThan(0, "without checked, it silently wraps to a negative number");
}
```

<details><summary>Hint</summary>

If the second line fails to compile with a "constant overflow" error, make sure `price` is a variable
(not `const`), so the multiplication happens at run time.
</details>

### Exercise 3: Read LINQ like English

Open [`HistoryRoom.cs` lines 666-671](../../src/Tradeground.Game/History/HistoryRoom.cs#L666-L671)
(`ReservedCash` and `ReservedUnits`). Write, in one plain-English sentence each, what they calculate.
Then rewrite `ReservedCash` in JavaScript using `.filter` and `.reduce`.

<details><summary>Hint</summary>

`ReservedCash`: for this trader's open **buy** orders, add up price times remaining quantity. That's the
cash already promised. `ReservedUnits`: this trader's open **sell** quantities plus their stop-loss
quantities.
</details>

---

## Check yourself

1. What's the difference between `string` and `string?` when nullable reference types are on?
2. Why is `Order` a class but `Trade` a `readonly record struct`?
3. What's the C# LINQ name for JavaScript's `.map` and `.filter`?
4. In `Actor<TRoom>`, what does `where TRoom : class` mean?
5. What does `checked(a * b)` do if the answer is too big for a `long`?

<details><summary>Answers</summary>

1. `string` must never be null; `string?` may be null and the compiler makes you check before using it.
2. An `Order` changes over time (its `Remaining` goes down) and must be the same shared object
   everywhere, so it's a class. A `Trade` is a small fact that never changes, and the engine makes many,
   so a struct avoids extra allocations; `record` gives value equality and `readonly` makes it immutable.
3. `.Select` and `.Where`.
4. A constraint: whatever type fills in `TRoom` must be a class (a reference type).
5. It throws an `OverflowException` instead of silently wrapping around to a wrong (often negative) value.
</details>

---

## Interview questions

**"What's the difference between a class, a record and a struct in C#?"**

> "A class is a reference type with identity, good for things that change, like a resting order whose
> remaining quantity goes down. A record is a class built for data: value equality, immutability and
> `with` copies, which is why all my API message types are records. A struct is a value type that's
> copied, so it's good for small immutable facts. In my engine, `Trade` is a `readonly record struct`
> because a trade never changes and the engine creates lots of them."

**"How does async/await work, and how is it different from JavaScript?"**

> "An async method returns a Task, which is like a Promise, and `await` frees the thread while waiting
> instead of blocking it. The difference from JavaScript is that .NET has a thread pool, so the code
> after an await can resume on a different thread, and two requests really can run at the same time.
> That's why I needed the actor model for my game rooms; in Node you get one thread for free."

**"What is dependency injection and why use it?"**

> "Classes declare what they need, usually in the constructor, and the framework supplies it from
> registrations at startup. In Tradeground the clock is injected as `TimeProvider` and saving results is
> injected as `IGameRecords`. In integration tests I register a fake clock and a fake records store, so
> a six-minute timed game plays instantly and I can check exactly what would be saved, without changing
> any app code."

**"Why did you use `long` for money instead of `decimal` or `double`?"**

> "Floating point can't represent values like 0.1 exactly, so sums drift. I store everything as whole
> integer cents in a `long`, which is exact and fast, and I use `checked` on the multiplications that
> could overflow, so an impossible value throws instead of wrapping into a wrong balance. `decimal` only
> appears for display, like percentages."

**"What's an extension method? Give an example."**

> "A static method that looks like an instance method because its first parameter has `this`. I use them
> to map game objects to API contracts, like `mode.ToSummary()`, so the game project doesn't need to know
> the wire format. My `Program.cs` also uses them: `app.MapHistoryEndpoints()` keeps each feature's
> routes in its own file."

---

## Words to know

| Word | Meaning |
|---|---|
| **Type** | What kind of value something is (`long`, `string`, `Order`). Fixed at build time. |
| **Record** | A class for data, with value equality and `with` copies. |
| **Struct** | A value type: copied when passed, no separate heap allocation. |
| **Nullable (`?`)** | The value may be null; the compiler makes you check. |
| **Property** | A field-like member with controlled get and set. |
| **LINQ** | C#'s query methods: `Select`, `Where`, `OrderBy`, `Sum`... |
| **Task** | C#'s Promise: a result that will arrive later. |
| **Generic** | A type or method with a type blank, like `List<T>` or `Actor<TRoom>`. |
| **Pattern matching** | Checking a value's shape and pulling out parts (`is { } node`). |
| **Extension method** | A static method you call like an instance method (`mode.ToSummary()`). |
| **Dependency injection** | Registering services once and having them handed to the code that needs them. |
| **Primary constructor** | Constructor parameters written after the class name. |
| **`checked`** | Throw on integer overflow instead of wrapping around. |
| **`sealed`** | Nobody can inherit from this class. |
| **`internal`** | Visible only inside the same project. |

---

Previous: [Lesson 01: The big picture](01-big-picture.md) | Next: [Lesson 03: The matching engine](03-matching-engine.md)
