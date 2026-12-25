# Lesson 01: The big picture

> Time: about 25 minutes. You need nothing installed to read this one. Exercises need the .NET 10 SDK.

## In one sentence

Tradeground is one website made of five C# projects that each have one job, and every click you make
travels through them in the same order: browser, shared shapes, API, game rules, matching engine, and
(sometimes) the database.

---

## 1. What Tradeground is, in plain English

Tradeground is a playground for learning to trade. Three games, pretend money, real market history:

| Game | What you do | What it teaches |
|---|---|---|
| **Up or Down** | Look at a real crypto chart frozen at "now" and guess if it goes up or down. | Reading charts. |
| **Trade Through History** | A real market from the past replays candle by candle. You buy and sell through an order book. | Orders, stop-losses, slippage. |
| **Market Maker** | Friends trade a contract whose value is the sum of hidden dice. | How trading firms think. |

You can play as a guest. If you sign in, your results are saved and shown on a dashboard.

That is the whole product. Everything else in this course is "how does it actually work".

---

## 2. The five projects are five departments

Imagine Tradeground is a small company. Each project in `src/` is one department, and each department
is only allowed to talk to certain other departments. That rule is what keeps the code tidy.

```
                       +----------------------------+
   Your browser  --->  |  Tradeground.Web           |  The shop front (what you see and click)
                       +-------------+--------------+
                                     | uses the forms from
                       +-------------v--------------+
                       |  Tradeground.Contracts     |  The forms both sides fill in
                       +-------------+--------------+
                                     | sent over HTTP / SignalR to
                       +-------------v--------------+
                       |  Tradeground.Api           |  Reception + switchboard
                       +------+--------------+------+
                              |              |
              asks the rules  |              |  saves results (optional)
                       +------v------+   +---v-------------------+
                       | Tradeground |   | PostgreSQL database   |  The filing cabinet
                       | .Game       |   | (via EF Core)         |
                       +------+------+   +-----------------------+
                              | uses
                       +------v------+
                       | Tradeground |  The engine room
                       | .Engine     |
                       +-------------+
```

One department at a time, plain English first:

### Tradeground.Engine: the engine room

The **order book and matching engine**. It holds buy and sell orders and decides who trades with whom,
at what price. It knows nothing about games, players, websites or databases. Pure logic, no I/O
(no files, no network, no clock). You give it orders; it gives you trades. That is all.

Files: [`Orders.cs`](../../src/Tradeground.Engine/Orders.cs), [`OrderBook.cs`](../../src/Tradeground.Engine/OrderBook.cs). Lesson 03 is all about it.

### Tradeground.Game: the rule book

The **game rules** sit on top of the engine: who is allowed to trade, how much money they have
(the ledger), risk limits, the hidden dice, the history replay, the computer traders, and the market
data files (embedded inside the project). Still pure: no network, no database, no clock.

Its project file says it out loud:

```xml
<!-- Game rules on top of the engine. Still pure: no I/O except reading its own embedded data files. -->
<ItemGroup>
  <ProjectReference Include="..\Tradeground.Engine\Tradeground.Engine.csproj" />
</ItemGroup>
```
From [`Tradeground.Game.csproj`](../../src/Tradeground.Game/Tradeground.Game.csproj). Lessons 04 and 05 cover it.

### Tradeground.Contracts: the forms both sides fill in

When the browser asks the server for something, both have to agree on the exact shape of the message.
`Contracts` holds those shapes (C# `record` types like `PlaceOrderRequest` and `HistoryRoomView`).
Both the API and the browser app reference this one project, so they literally use the same types and
**can't disagree**.

Think of it as a printed form. The shop front fills it in, reception reads it. Nobody invents their own
version.

### Tradeground.Api: reception and switchboard

The **server**. It receives HTTP requests, checks who you are (secret keys in headers, or a sign-in
cookie), passes the work to the right game room, and replies with JSON. It also pushes live updates
over **SignalR** (lesson 07), runs the Trade Through History clock, and talks to the database when
accounts are switched on. It also *serves the browser app's files*, so the whole site is one address
and one container.

Lesson 06 covers it.

### Tradeground.Web: the shop front

The **browser app**, written in C# with **Blazor WebAssembly**. Your browser downloads it and runs it.
Pages like `UpOrDown.razor` and `HistoryGame.razor` live here. It calls the API with typed HTTP
requests and listens to SignalR for live updates.

If you know React: a `.razor` file is like a React component. It mixes markup and code, re-renders
when state changes, and handles clicks with `@onclick` instead of `onClick`.

### The database: the filing cabinet

PostgreSQL, reached through **EF Core** (an ORM, like Mongoose is for MongoDB). It is **optional**.
Without a connection string the app runs for guests only, and saving results does nothing. Lesson 08
covers it in depth. For now, just know the games never talk to the database directly. They talk to an
interface called `IGameRecords`:

```csharp
public interface IGameRecords
{
    Task RecordChartCallAsync(string userId, ChartCallRecord call, CancellationToken cancellationToken = default);

    Task RecordHistoryResultAsync(string userId, HistoryResultRecord result, CancellationToken cancellationToken = default);
}
```
From [`GameRecords.cs` lines 12-17](../../src/Tradeground.Api/Records/GameRecords.cs#L12-L17).

With no database, a do-nothing version (`NoGameRecords`) is plugged in. With a database, the real one
(`EfGameRecords`) replaces it. The games never know the difference.

---

## 3. Why are there so many projects? (The rule of arrows)

Look at the arrows in the picture. They only point **downwards**. That is on purpose:

- The **Engine** depends on nothing.
- The **Game** depends only on the Engine.
- **Contracts** depends only on the Engine (it reuses simple types like `Side` and `BookSnapshot`).
- The **Api** depends on Game, Contracts and Web (to serve its files).
- **Web** depends only on Contracts.

A project can only use code from projects it references. So the arrows are enforced by the compiler,
not by good intentions.

The pay-off: you can test the engine with zero setup (no server, no database), you can swap the
database for nothing at all, and the most important rule of the whole project, which is next, is easy
to guarantee.

---

## 4. The most important rule: the browser never references Tradeground.Game

### Plain English first

Blazor WebAssembly works by **downloading every DLL the browser app references into your browser**.
Everything. Anyone can open the browser's developer tools, save those files, and decompile them back
into readable C#.

Now think about what lives inside `Tradeground.Game`:

- `crypto-moments.json`: every Up or Down chart, **including the future candles** you are trying to guess.
- `history-scenarios.json`: every Trade Through History market, **including how it ends**.
- The hidden dice logic for Market Maker.

If the browser app referenced `Tradeground.Game`, the answers to every game would ship to every player.
It would be like a teacher handing out the exam with the answer sheet stapled to the back.

So the rule is: **Web references Contracts only. Contracts never references Game.**

### Where the code says it

The Contracts project file explains it right where someone might be tempted to break it:

```xml
<!--
  The shapes the API and the browser app exchange, shared by both so they can never disagree.
  Deliberately does NOT reference Tradeground.Game: that assembly holds the chart data (including the
  future candles) and the hidden dice logic, and anything referenced here ships to the browser.
-->
<ItemGroup>
  <ProjectReference Include="..\Tradeground.Engine\Tradeground.Engine.csproj" />
</ItemGroup>
```
From [`Tradeground.Contracts.csproj`](../../src/Tradeground.Contracts/Tradeground.Contracts.csproj).

And the Web project only references Contracts:

```xml
<ProjectReference Include="..\Tradeground.Contracts\Tradeground.Contracts.csproj" />
```
From [`Tradeground.Web.csproj`](../../src/Tradeground.Web/Tradeground.Web.csproj).

### A test that fails if anyone breaks the rule

Comments can be ignored. Tests can't. This test asks .NET "which assemblies does the browser app
reference?" and fails if `Tradeground.Game` (or the Api) is on the list:

```csharp
[Fact]
public void The_browser_app_never_ships_the_game_logic()
{
    var referenced = typeof(Format).Assembly.GetReferencedAssemblies().Select(a => a.Name).ToList();

    referenced.ShouldContain("Tradeground.Contracts");
    referenced.ShouldNotContain("Tradeground.Game");
    referenced.ShouldNotContain("Tradeground.Api");
}
```
From [`WebTests.cs` lines 93-101](../../tests/Tradeground.Web.Tests/WebTests.cs#L93-L101).

`typeof(Format).Assembly` means "the DLL that the `Format` class lives in", which is the browser app.

### The second layer: the server keeps secrets until it is safe

Not referencing Game stops the *code and data files* reaching the browser. But the server still has to
send *some* data. So the server is careful about *what* it sends and *when*:

- Up or Down sends only the 60 history candles until you call. The future arrives only after.
- Prices are shown as an **index where "now" is 100.00**, so you can't recognise Bitcoin at 64,000.
- Trade Through History sends only candles already played. The market's name and dates are revealed
  only once the game has finished.

For example, this method decides which candles you are allowed to see:

```csharp
/// <summary>The history before the call; the whole frame (history and future) after it.</summary>
public IReadOnlyList<Candle> Visible(Timeframe timeframe)
{
    var frame = Moment.Frame(timeframe);
    return IsCalled ? frame : frame.Take(ChartMoment.HistoryCandles).ToList();
}
```
From [`ChartRound.cs` lines 41-46](../../src/Tradeground.Game/Charts/ChartRound.cs#L41-L46).

In interviews this is called **"never trust the client"**: anything sent to a browser can be read, so
secrets stay on the server.

---

## 5. The journey of one click: an Up or Down call

You are looking at a chart. You click **Up**. What happens, step by step?

```mermaid
sequenceDiagram
    participant You
    participant Page as UpOrDown.razor (browser)
    participant Api as TradegroundApi.cs (browser)
    participant End as ChartEndpoints.cs (server)
    participant Store as ChartRunStore (server)
    participant Game as ChartRound (Game)
    participant Db as IGameRecords / PostgreSQL

    You->>Page: click Up
    Page->>Api: CallChart(key, Up, "1h")
    Api->>End: POST /api/charts/mine/call<br/>header X-Chart-Key, body {direction, timeframe}
    End->>Store: Use(key, run => ...)  (takes a lock)
    Store->>Game: run.Call(Up, 1h)
    Game-->>Store: CallResult (right / wrong / flat)
    Store-->>End: ChartView (now including the future)
    End->>Db: RecordChartCallAsync (only if signed in)
    End-->>Api: 200 OK + JSON
    Api-->>Page: ApiResult<ChartView>
    Page->>You: replay the future candle by candle
```

### Step 1: the button (browser)

```razor
<button class="call call-up ..." type="button" disabled="@busy" aria-keyshortcuts="ArrowUp" @onclick="() => Call(Direction.Up)">
```
From [`UpOrDown.razor` line 68](../../src/Tradeground.Web/Pages/UpOrDown.razor#L68).

`@onclick` is React's `onClick`. `disabled="@busy"` stops double clicks while a request is in flight.

### Step 2: the page's `Call` method (browser)

```csharp
private async Task Call(Direction direction)
{
    if (busy || key is null || chart is null || chart.Result is not null)
    {
        return;
    }

    busy = true;
    pendingCall = direction;
    var response = await Api.CallChart(key, direction, timeframe);
    busy = false;
    ...
    chart = called;
    ...
    await Replay();
}
```
From [`UpOrDown.razor` lines 312-339](../../src/Tradeground.Web/Pages/UpOrDown.razor#L312-L339).

The guard clause at the top means: do nothing if we are already busy, have no chart key, or this chart
was already called. `await` waits for the server without freezing the page (lesson 02).

### Step 3: the typed HTTP call (browser)

All API calls live in one class:

```csharp
public Task<ApiResult<ChartView>> CallChart(string key, Direction direction, string timeframe) =>
    Send(HttpMethod.Post, "api/charts/mine/call", Json.ChartView, Body(new CallRequest(direction, timeframe), Json.CallRequest), (ApiHeaders.ChartKey, key));
```
From [`TradegroundApi.cs` lines 69-70](../../src/Tradeground.Web/Services/TradegroundApi.cs#L69-L70).

`CallRequest` and `ChartView` come from **Contracts**, the shared forms. `ApiHeaders.ChartKey` is the
string `"X-Chart-Key"`, also from Contracts, so both sides spell it the same way. The key is the secret
the server gave you when you started your run.

### Step 4: the endpoint (server)

The server matched `POST /api/charts/mine/call` to this method:

```csharp
// Check and call under one lock, so a double-click can't call the same chart twice.
var outcome = store.Use(http.Headers[ApiHeaders.ChartKey].ToString(), run =>
{
    if (run.Current is not { IsCalled: false })
    {
        return new CallOutcome(null, null);
    }

    var result = run.Call(request.Direction == Direction.Up ? GameDirection.Up : GameDirection.Down, timeframe);
    ...
    return new CallOutcome(ChartMapping.ToView(run, timeframe), record);
});
```
From [`ChartEndpoints.cs` lines 102-114](../../src/Tradeground.Api/Charts/ChartEndpoints.cs#L102-L114).

`store.Use` finds your run by its key and runs the code **while holding a lock** on it
([`ChartRunStore.cs` lines 40-53](../../src/Tradeground.Api/Charts/ChartRunStore.cs#L40-L53)). A solo run
has one player, so a simple lock is enough. (Multiplayer rooms need something stronger, the actor
model, in lesson 06.)

### Step 5: the game rule (Game)

```csharp
var end = Moment.Frame(timeframe)[^1].Close;
Direction? actual = end.CompareTo(Moment.PriceNow) switch
{
    > 0 => Direction.Up,
    < 0 => Direction.Down,
    _ => null,
};

Result = new CallResult(timeframe, call, actual, actual is null ? null : actual == call, Moment.PriceNow, end);
```
From [`ChartRound.cs` lines 68-76](../../src/Tradeground.Game/Charts/ChartRound.cs#L68-L76).

Plain English: take the last candle's close in the future, compare it with the price at "now". Higher
is Up, lower is Down, exactly equal is "flat" (`null`). You were right if the actual direction equals
your call.

Notice: Up or Down never touches the **Engine**. There is no order book in this game. Not every click
goes through every layer.

### Step 6: save it (only if you are signed in)

```csharp
if (outcome is { Record: { } call } && user.FindFirstValue(ClaimTypes.NameIdentifier) is { } userId)
{
    await records.RecordChartCallAsync(userId, call, CancellationToken.None);
}
```
From [`ChartEndpoints.cs` lines 119-122](../../src/Tradeground.Api/Charts/ChartEndpoints.cs#L119-L122).

Guests have no user id, so nothing is saved. Note it is saved **after** the lock is released, so a slow
database never holds up the game.

### Step 7: reply

The endpoint returns `Results.Ok(view)`: status 200 and the `ChartView` as JSON, now with the future
candles. The browser turns the JSON back into a `ChartView` object and replays the future one candle at
a time.

---

## 6. The journey of one click: a Trade Through History order

This one goes all the way down to the engine. You type "buy 10 at market" and press the button.

```
 Browser                          Server (Api)                       Game                    Engine
 -------                          ------------                       ----                    ------
 HistoryGame.razor Submit()
   -> TradegroundApi.PlaceHistoryOrder
      POST /api/history/rooms/{code}/orders
      header X-History-Key
                       --------->  HistoryEndpoints.PlaceOrder
                                     room.Ask(r => ...)  (actor mailbox)
                                                      ------>  HistoryRoom.Submit
                                                                 checks: running? player? qty?
                                                                 CheckRisk (enough free cash?)
                                                                 Execute
                                                                             ------>  OrderBook.Submit
                                                                                        match against asks
                                                                             <------  OrderResult + trades
                                                                 Ledger.Apply each trade
                                                      <------  OrderResult
                                     push "historyBook" + "historyTrades" over SignalR
                       <---------  200 OK + PlaceOrderResponse JSON
 Describe(...) -> "Bought 10 at 100.05."
```

Step by step with the real code:

1. **Browser** builds the request from the shared form:
   ```csharp
   var response = await Api.PlaceHistoryOrder(Code, seat.PlayerKey, new PlaceOrderRequest(side, type, quantity, price));
   ```
   [`HistoryGame.razor` line 1183](../../src/Tradeground.Web/Pages/HistoryGame.razor#L1183)

2. **Api endpoint** turns it into an engine `OrderRequest` and hands it to the room's **actor**, which
   runs work for a room one item at a time (lesson 06):
   ```csharp
   var outcome = await room.Ask(r => r.IsPerson(key)
       ? (Result: r.Submit(order), Snapshot: r.Snapshot())
       : default((OrderResult Result, BookSnapshot Snapshot)?));
   ```
   [`HistoryEndpoints.cs` lines 267-269](../../src/Tradeground.Api/History/HistoryEndpoints.cs#L267-L269)

3. **Game** checks the rules before anything reaches the book:
   ```csharp
   if (CheckRisk(request) is { } rejection)
   {
       return OrderResult.Rejected(0, rejection);
   }

   return Execute(request);
   ```
   [`HistoryRoom.cs` lines 344-349](../../src/Tradeground.Game/History/HistoryRoom.cs#L344-L349)

4. **Engine** matches the order (lesson 03) and returns the trades.

5. **Game** books every trade in the ledger, so cash and units move between accounts:
   ```csharp
   var result = _book.Submit(request);
   ...
   foreach (var trade in result.Trades)
   {
       _ledger.Apply(trade);
   ```
   [`HistoryRoom.cs` lines 676-683](../../src/Tradeground.Game/History/HistoryRoom.cs#L676-L683)

6. **Api** tells everyone in the room about the new book and trades over SignalR, then replies to you:
   ```csharp
   await group.SendAsync(HistoryEvents.BookUpdated, o.Snapshot);
   ...
   return Results.Ok(o.Result.ToResponse());
   ```
   [`HistoryEndpoints.cs` lines 279-287](../../src/Tradeground.Api/History/HistoryEndpoints.cs#L279-L287)

7. **Browser** turns the response into a sentence like "Bought 10 at 100.05." in `Describe`
   ([`HistoryGame.razor` lines 1192-1214](../../src/Tradeground.Web/Pages/HistoryGame.razor#L1192-L1214)).

The thing to notice: **each layer does one job.** The endpoint does not know the risk rules. The room
does not know about HTTP. The engine does not know about cash. That separation is what you will be
praised for in interviews.

---

## 7. Where things are (a cheat sheet)

| I want to find... | Look in |
|---|---|
| How orders match | `src/Tradeground.Engine/OrderBook.cs` |
| Cash and positions | `src/Tradeground.Game/Ledger.cs` |
| Market Maker rules | `src/Tradeground.Game/GameRoom.cs` |
| Trade Through History rules | `src/Tradeground.Game/History/HistoryRoom.cs` |
| The computer traders | `src/Tradeground.Game/History/ComputerTraders.cs` |
| How the server starts | `src/Tradeground.Api/Program.cs` |
| URLs (endpoints) | `src/Tradeground.Api/Endpoints/`, `History/`, `Charts/`, `Accounts/` |
| One worker per room | `src/Tradeground.Api/Rooms/RoomActor.cs` |
| Live updates | `src/Tradeground.Api/Hubs/MarketHub.cs` |
| Shapes sent over the wire | `src/Tradeground.Contracts/` |
| Pages you see | `src/Tradeground.Web/Pages/` |
| Tests | `tests/` (one test project per source project, plus E2E) |

---

## Your turn

### Exercise 1: Run it and find each department

1. From the repo root run `dotnet run --project src/Tradeground.Api`.
2. Open http://localhost:5080 and play one Up or Down call.
3. Open your browser's developer tools, Network tab. Click Up or Down again. Find the request to
   `api/charts/mine/call`. Look at the request headers and the JSON response.

<details><summary>Hint</summary>

Filter the Network tab by "Fetch/XHR". The header is `X-Chart-Key`. Before the call, the `candles`
list you get back (from `POST api/charts`, or `GET api/charts/mine` when you switch timeframe) has 60
items and `result` is `null`; the response to the call has 80 (60 history + 20 future) and a `reveal`
naming the market.
</details>

### Exercise 2: Break the most important rule (then undo it)

1. Open `src/Tradeground.Web/Tradeground.Web.csproj` and add a reference to the Game project:
   `<ProjectReference Include="..\Tradeground.Game\Tradeground.Game.csproj" />`
2. Use one type from Game so the reference ends up in the compiled DLL. For example, inside the
   `Format` class in `src/Tradeground.Web/Services/Format.cs`, add
   `public static Type Leak => typeof(Tradeground.Game.Ledger);`
3. Run `dotnet test tests/Tradeground.Web.Tests`. Watch `The_browser_app_never_ships_the_game_logic`
   fail. Read the failure message.
4. Undo both changes with `git checkout -- src/Tradeground.Web`.

<details><summary>Hint</summary>

If the test still passes, it is because .NET only lists assemblies you actually *use* in compiled code.
That is why step 2 matters.
</details>

### Exercise 3: Trace a click with a breakpoint

1. Open the solution in Visual Studio or Rider (or VS Code with C# Dev Kit).
2. Put breakpoints in `ChartEndpoints.Call` (the server) and in `ChartRound.Call` (the game).
3. Start the Api project with the debugger, open the site, and click Up.
4. When each breakpoint hits, look at the Call Stack window and write down the chain of methods.

<details><summary>Hint</summary>

The browser code runs in WebAssembly, so breakpoints in `UpOrDown.razor` need the browser debugger.
Server breakpoints are the easy ones to start with.
</details>

---

## Check yourself

1. Which project is allowed to reference no other Tradeground project at all?
2. Why would referencing `Tradeground.Game` from the browser app be a disaster?
3. Does an Up or Down call go through the matching engine?
4. What is the job of `Tradeground.Contracts`?
5. What happens to saving results when no database is configured?

<details><summary>Answers</summary>

1. `Tradeground.Engine`. It depends on nothing.
2. Blazor WebAssembly downloads every referenced DLL into the browser, and `Tradeground.Game` contains
   the future candles, the history endings and the dice logic. Players could decompile it and read the
   answers.
3. No. Up or Down only compares the last future close with the price at "now". There is no order book.
4. It holds the request and response shapes shared by the API and the browser app, so the two can never
   disagree about the format of a message.
5. A do-nothing `NoGameRecords` is used. Games still work; nothing is saved.
</details>

---

## Interview questions

**"Walk me through the architecture of your project."**

> "It's five .NET projects with one job each. The Engine is a pure limit order book: orders in, trades
> out, no I/O. The Game project puts the rules on top: ledger, risk checks, the hidden values, the
> history replay and computer traders. Contracts holds the request and response types that the API and
> the browser share. The API is ASP.NET Core minimal APIs plus a SignalR hub, with one actor per game
> room. The front end is Blazor WebAssembly, so it's C# end to end. Dependencies only point downwards,
> which means I can unit test the engine and the game rules with no server or database."

**"How do you stop players cheating by looking at the client code?"**

> "Two layers. First, the browser app only references the Contracts project, never the Game project
> that holds the market data and dice. Blazor ships every referenced assembly to the browser, so that
> matters, and there's a unit test that fails if anyone adds the reference. Second, the server only
> sends what the player is allowed to see: history candles before a call, future candles after, prices
> as an index so the market can't be recognised, and the market's name only after the game ends."

**"Why separate the engine from the game rules?"**

> "The engine is the part that has to be fast and correct, so I wanted it small and pure. It doesn't
> know about cash, players or HTTP, so its tests are simple and it's deterministic: the same orders
> always give the same trades. Both games, Market Maker and Trade Through History, reuse the same engine
> with different rules on top."

**"What happens if your database goes down?"**

> "Games keep working. They only talk to an `IGameRecords` interface. Saving is best effort: it's done
> after the game logic, off the room's worker, and failures are logged rather than shown as errors. With
> no database configured at all, a do-nothing implementation is registered and the app runs for guests."

---

## Words to know

| Word | Meaning |
|---|---|
| **Project** | One `.csproj` file and its code. Builds into one DLL (assembly). |
| **Assembly / DLL** | The compiled output of a project. |
| **Reference** | Project A "references" project B if A is allowed to use B's code. |
| **Blazor WebAssembly** | Runs C# in the browser by downloading the .NET runtime and your DLLs. |
| **Endpoint** | A URL plus HTTP method the server answers, like `POST /api/charts/mine/call`. |
| **Contract** | The agreed shape of a message between two systems. |
| **Order book** | The list of buy and sell orders waiting to trade. |
| **Ledger** | The record of everyone's cash and holdings. |
| **Never trust the client** | Assume anything in the browser can be read or changed. |
| **SignalR** | A library for the server to push messages to browsers in real time. |

---

Next: [Lesson 02: C# essentials](02-csharp-essentials.md)
