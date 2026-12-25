# Lesson 10: Testing, from one rule to two browsers trading live

> About 30 minutes, plus the exercises. You need: the .NET 10 SDK; Docker for the database tests.
> Previous: [09 Blazor and design](09-blazor-and-design.md) · [Course index](README.md) ·
> Next: [11 Security](11-security.md)

## In one sentence

Tradeground has 270 automated tests in five layers (unit, property-based, integration, database and
real-browser end-to-end), each catching a different kind of bug, from "a trade happened at the wrong
price" to "new players never see the guide".

---

## Part 1: The plain-English picture

### Why have tests at all?

A test is a small program that uses your code and checks the result. Run them after every change and
they tell you in seconds whether you broke something. Without them, every change means clicking
through the whole site by hand, and you'd still miss things.

### The testing pyramid

Imagine checking a new car:

- **Unit tests** = testing each part on a bench. Does the brake pad grip? Fast, cheap, thousands of them.
- **Integration tests** = bolting parts together and testing on a rig. Do the brakes stop the wheel
  when the pedal is pressed?
- **End-to-end (E2E) tests** = a test driver drives the real car around a track. Slow, expensive, a
  handful of them, but they catch things nothing else does.

```
                 /\
                /E2E\          6 tests     real browser, real server     slow, few
               /------\
              /  DB    \      21 tests     real PostgreSQL in Docker
             /----------\
            / Integration \   ~65 tests    real app in memory over HTTP and SignalR
           /--------------\
          / Unit + property \ ~178 tests   one class or rule at a time         fast, many
         /------------------\
```

(The bottom layer is the Engine, Game and Web test projects: 23 + 79 + 76 = 178. The Api.Tests
project's 86 split into 21 database tests and 65 others, mostly integration tests plus a few pure
unit tests such as `StatsMathTests`. Add the 6 E2E tests and you get 270. Exact per-project counts
are below.)

The shape matters: most tests at the bottom where they're fast and precise, a few at the top where
they're slow but realistic. A pyramid upside down (mostly E2E) gives you a slow, flaky suite where a
failure doesn't say *what* broke.

### This repo's 270 tests

You can list every test yourself with `dotnet test --list-tests`. Per project:

| Project | Tests | What's in it |
|---|---|---|
| `Tradeground.Engine.Tests` | 23 | Order book rules (examples) + 5 property tests, one of them model-based |
| `Tradeground.Game.Tests` | 79 | Game rules, ledger, history replay, charts + 6 property tests |
| `Tradeground.Api.Tests` | 86 | Integration tests of the real app, stats maths, and 21 database tests |
| `Tradeground.Web.Tests` | 76 | Formatting, chart maths and the "browser never ships the answers" test |
| `Tradeground.E2E` | 6 | Real Chromium playing the games |
| **Total** | **270** | |

A `[Theory]` with five `[InlineData]` rows counts as five tests, and each FsCheck property counts as
one test even though it runs 100 to 300 random cases inside.

### Tools, one line each

| Tool | Job |
|---|---|
| **xUnit** | The test framework: finds methods marked `[Fact]` or `[Theory]` and runs them. (Like Jest for JavaScript.) |
| **Shouldly** | Readable assertions: `result.ShouldBe(50)`, with clear failure messages. |
| **FsCheck** | Property-based testing: generates hundreds of random inputs and checks a rule holds for all. |
| **WebApplicationFactory** | Boots the real ASP.NET Core app in memory so tests can call it over HTTP. |
| **FakeTimeProvider** | A clock that only moves when the test moves it. |
| **Testcontainers** | Starts a throwaway PostgreSQL in Docker for the database tests. |
| **Playwright** | Drives a real browser (headless Chromium): click, type, wait for text. |
| **BenchmarkDotNet** | Measures speed (not a test; runs nightly). |

---

## Part 2: Walk the real code, layer by layer

### 2.1 Unit tests: test names as sentences

[OrderBookTests.cs](../../tests/Tradeground.Engine.Tests/OrderBookTests.cs#L20-L33), lines 20 to 33:

```csharp
[Fact]
public void Trades_execute_at_the_resting_orders_price()
{
    _book.Submit(OrderRequest.Limit("alice", Side.Sell, price: 50, quantity: 5));

    var result = _book.Submit(OrderRequest.Limit("bob", Side.Buy, price: 55, quantity: 5));

    result.Status.ShouldBe(OrderStatus.Filled);
    var trade = result.Trades.ShouldHaveSingleItem();
    trade.Price.ShouldBe(50, "the maker set the price; the taker accepted it");
    ...
}
```

Things to copy into your own tests:

- **The name is a sentence that states a rule of the market.** Read the list of test names and you
  have a specification: `Better_prices_match_first`, `At_the_same_price_the_earlier_order_matches_first`,
  `A_trader_never_trades_with_themselves`. When one fails, the name tells you which rule broke.
- **Arrange, Act, Assert**, separated by blank lines: set up (Alice sells), do one thing (Bob buys),
  check (the price is Alice's 50).
- **A reason in the assertion**: `"the maker set the price; the taker accepted it"` is printed if it
  fails.
- `_book` is a new `OrderBook` for every test, because xUnit creates a fresh instance of the test class
  per test. Tests can't leak state into each other.

A `[Theory]` runs the same test with different data. From
[StatsMathTests.cs](../../tests/Tradeground.Api.Tests/Accounts/StatsMathTests.cs), the display-name
rule is checked with rows like `("Ana", true)`, `("ab", false)`, `("<script>", false)` and a Cyrillic
`"Аna"` that *looks* like "Ana" (`false`, so nobody can impersonate another player).

Pure functions are the easiest things to unit test. `StatsMath` was written as pure functions on
purpose ("so they are unit tested without a database", says its summary), for example
[StatsMathTests.cs](../../tests/Tradeground.Api.Tests/Accounts/StatsMathTests.cs#L8-L12):

```csharp
[Fact]
public void A_wrong_call_ends_a_streak_but_a_flat_one_does_not()
{
    StatsMath.Streaks([true, true, null, true, false, true]).ShouldBe((1, 3));
}
```

### 2.2 Property-based tests: rules that hold for *any* input

An example test checks one scenario you thought of. But bugs live in scenarios you *didn't* think of.

A **property** is a rule that must be true for every possible input. Instead of writing examples,
you let FsCheck generate hundreds of random ones. Analogy: instead of testing a calculator with "2 + 3",
you check "a + b always equals b + a" for 300 random pairs.

[OrderBookPropertyTests.cs](../../tests/Tradeground.Engine.Tests/OrderBookPropertyTests.cs#L16-L26),
lines 16 to 26:

```csharp
[Property(MaxTest = Runs)]          // Runs = 300
public void Book_is_never_crossed(int[] ops)
{
    Simulate(ops, afterEachStep: book =>
    {
        if (book.BestBid is { } bid && book.BestAsk is { } ask)
        {
            bid.ShouldBeLessThan(ask, "a crossed book means a trade that should have happened did not");
        }
    });
}
```

- FsCheck invents `int[] ops`: random arrays of random numbers, 300 times.
- `Simulate` (lines 160 to 193) turns those numbers into a realistic stream of orders: 4 traders,
  prices clustered around 100 so they often cross, about 1 in 8 market orders, about 1 in 16 cancels.
- After **every** step, the **invariant** is checked: the best bid must be below the best ask. If a
  buyer at 101 and a seller at 100 are both resting, a trade that should have happened didn't.

The **invariants** the repo checks on random sessions (also listed in the README):

| Invariant | Where |
|---|---|
| The book is never crossed | `OrderBookPropertyTests`, `HistoryRoomPropertyTests` |
| Every order is fully accounted for (filled + resting = submitted) | `OrderBookPropertyTests` |
| Trades happen at the maker's price and respect both limits; no self-trades | `OrderBookPropertyTests` |
| The same orders always produce the same trades (determinism) | `OrderBookPropertyTests` |
| Total cash and contracts never change; position limits hold; P&L sums to zero | `GameRoomPropertyTests` |
| Nobody's cash or units go negative in Trade Through History | `HistoryRoomPropertyTests` |

The money one is a beauty.
[GameRoomPropertyTests.cs](../../tests/Tradeground.Game.Tests/GameRoomPropertyTests.cs#L11-L27):

```csharp
r.Ledger.TotalCash.ShouldBe(mode.StartingCash * Players.Length, "cash only moves between players");
r.Ledger.TotalPosition.ShouldBe(0, "every long contract has a matching short");
...
room.Settle().Results.Sum(r => r.ProfitAndLoss).ShouldBe(0, "trading is zero-sum");
```

If any code path ever created or destroyed money (the classic trading-system bug), this fails.

**Shrinking.** When a property fails, FsCheck doesn't hand you a 200-number array. It **shrinks** it:
tries smaller and simpler versions until it finds the smallest input that still fails, often just
two or three orders. That's your bug report.

### 2.3 Model-based testing: compare with a simple twin

The real order book is optimised (sorted price levels, linked lists, a dictionary by id). How do you
know it's right? Build a **model**: a deliberately simple version that's obviously correct, run both
on the same random input, and check they agree.

[OrderBookPropertyTests.cs](../../tests/Tradeground.Engine.Tests/OrderBookPropertyTests.cs#L85-L133),
lines 85 to 133. The model is just a `Dictionary<long, long>` of "order id → quantity still resting":

```csharp
case SubmitStep { Result: var result }:
    foreach (var trade in result.Trades)
    {
        model[trade.MakerOrderId] -= trade.Quantity;      // the maker's order shrinks
        ...
    }
    if (result.RestingQuantity > 0)
    {
        model[result.OrderId] = result.RestingQuantity;   // what's left rests
    }
```

At the end (lines 124 to 132):

```csharp
book.OpenOrderCount.ShouldBe(model.Count);
foreach (var (orderId, remaining) in model)
{
    book.FindOrder(orderId).ShouldNotBeNull().Remaining.ShouldBe(remaining);
}
```

Analogy: an accountant keeps a hand-written ledger next to the computer system. Any difference means
someone made a mistake, and the fancy system is the likelier culprit.

### 2.4 Integration tests: the real app, in memory

`WebApplicationFactory<Program>` starts the **real** app (routing, JSON, DI, SignalR, middleware)
inside the test process, and gives you an `HttpClient` wired straight to it, with no network port. That's
why [Program.cs](../../src/Tradeground.Api/Program.cs#L105) ends with `public partial class Program`:
the tests need to name it.

[RoomApiTests.cs](../../tests/Tradeground.Api.Tests/RoomApiTests.cs) (comment at the top: "these tests
talk to it over HTTP exactly like a browser would") checks things unit tests can't: that an order
without a valid `X-Trader-Key` gets a 401, that only the host can settle, that a SignalR subscriber
receives live book updates.

**The fake clock.** Trade Through History plays one candle every few seconds for up to 6 minutes.
Waiting 6 real minutes per test is out of the question. The ticker doesn't read the real time; it
asks an injected `TimeProvider`
([HistoryTicker.cs](../../src/Tradeground.Api/History/HistoryTicker.cs#L39-L45)):

```csharp
var wait = started + (room.Interval * n) - time.GetUtcNow();
if (wait > TimeSpan.Zero)
{
    await Task.Delay(wait, time, room.Stopping);
}
```

`Task.Delay(wait, time, ...)` waits on *that* clock. In production it's `TimeProvider.System` (the
real clock, registered in [Program.cs](../../src/Tradeground.Api/Program.cs#L23)). In tests,
[HistoryApiTests.cs](../../tests/Tradeground.Api.Tests/HistoryApiTests.cs#L27-L43) swaps in a fake:

```csharp
public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));
public RecordingGameRecords Records { get; } = new();

protected override void ConfigureWebHost(IWebHostBuilder builder)
{
    builder.ConfigureServices(services =>
    {
        services.AddSingleton<TimeProvider>(Clock);
        services.AddSingleton<IGameRecords>(Records);
        services.AddSingleton<IStartupFilter, TestSignIn>();
    });
}
```

Three swaps, three lessons:

1. **`FakeTimeProvider`**: time only moves when the test says. `factory.Clock.Advance(TimeSpan.FromMinutes(2))`
   (line 112) plays a whole 2-minute game instantly.
2. **`RecordingGameRecords`** (lines 64 to 75): a fake `IGameRecords` that just remembers what was
   saved. The test then checks the right result was saved for `"user-42"`. This only works because
   the games depend on the interface (lesson 08).
3. **`TestSignIn`** (lines 46 to 61): a tiny middleware that turns an `X-Test-User` header into a
   signed-in user, so tests can be "signed in" without a database.

This is why "inject time" is a key design decision in the README: code that reads `DateTime.Now`
directly can't be tested like this.

The test itself, [lines 96 to 131](../../tests/Tradeground.Api.Tests/HistoryApiTests.cs#L96-L131),
creates a solo game, buys 10 units, advances the clock 2 minutes, waits for "Finished", and checks
the final value, the buy-and-hold comparison, the reveal and the saved record.

### 2.5 Database tests: a real PostgreSQL in Docker

You *could* test database code against an in-memory fake, but fakes don't behave like PostgreSQL:
no `FILTER`, no unique-index violations, no cascade deletes. So the 21 account tests use a **real**
PostgreSQL, started by Testcontainers.

[PostgresTestSupport.cs](../../tests/Tradeground.Api.Tests/Accounts/PostgresTestSupport.cs#L77-L117),
lines 77 to 117:

- **One container for all the account tests** (`ICollectionFixture`): starting PostgreSQL takes a
  few seconds, so it's shared.
- **A fresh, empty database per test** (`CREATE DATABASE test_<guid>`), so tests can't see each
  other's players or leaderboards.
- The image is `postgres:17-alpine`, "the same major version as production".
- `AccountsApp` (lines 120 to 148) is a `WebApplicationFactory` with the connection string set, so
  the real app starts, runs its migrations, and switches accounts on. Its `Browser()` client uses
  `https://localhost` and keeps cookies, because the sign-in cookie is `Secure`.

**Skip vs fail.** [Lines 18 to 27](../../tests/Tradeground.Api.Tests/Accounts/PostgresTestSupport.cs#L18-L27)
define `[DockerFact]`: on your laptop without Docker running, these tests are **skipped** with a
clear reason. In CI (`CI=true`), they're **never** skipped: if Docker were missing there, they fail
loudly rather than silently not running. A test that quietly doesn't run is worse than no test.

Example: [AccountApiTests.cs](../../tests/Tradeground.Api.Tests/Accounts/AccountApiTests.cs#L52-L73)
checks that a wrong password, an unknown email and a locked account all get **exactly the same
message** (a security rule from lesson 11).

### 2.6 End-to-end tests: Playwright drives a real browser

Everything so far talks to the server directly. But players use a **browser**: the Blazor app has to
download and start, buttons have to be wired to the right API calls, and a SignalR message has to
reach *another* player's screen. Only a real browser tests that.

[LiveApp.cs](../../tests/Tradeground.E2E/LiveApp.cs#L17-L68), lines 17 to 68, sets the stage once for
all E2E tests:

```csharp
public FakeTimeProvider Clock { get; } = new(DateTimeOffset.UtcNow);
...
_factory = _root.WithWebHostBuilder(web =>
{
    if (_database is not null)
        web.UseSetting("ConnectionStrings:Tradeground", _database.GetConnectionString());
    web.ConfigureServices(services => services.AddSingleton<TimeProvider>(Clock));
});
_factory.UseKestrel(0);          // a real port the OS picks, because a browser needs an address
_factory.StartServer();
...
Browser = await _playwright.Chromium.LaunchAsync(new() { Headless = true });
```

- The real app on a **real port** (Kestrel), not the in-memory server.
- A **throwaway PostgreSQL** when Docker is available (always in CI), so accounts work.
- The same **fake clock** idea, now driving a browser game.
- One headless Chromium shared by every test.

`NewVisitorAsync` (lines 75 to 89) opens a fresh **browser context**: its own cookies and storage,
"like a different person on a different device". It marks the first-time guides as seen so they don't
cover the page, using `AddInitScriptAsync`; Playwright injects that through the browser's debugging
protocol, so the site's CSP doesn't block it.

**Two players trading live.** [PlayTests.cs](../../tests/Tradeground.E2E/PlayTests.cs#L49-L69),
lines 49 to 69:

```csharp
var seller = await JoinAsync(room.Code);     // browser 1
var buyer = await JoinAsync(room.Code);      // browser 2

await PlaceAsync(seller, "Sell", "Limit", quantity: 3, price: 40);
var buyerBook = buyer.Locator(".panel-book");
await Expect(buyerBook).ToContainTextAsync("40");            // arrived over SignalR, no refresh

await PlaceAsync(buyer, "Buy", "Market", quantity: 3, price: null);
await Expect(seller.Locator(".panel-tape")).ToContainTextAsync("40");
await Expect(buyer.Locator(".panel-tape")).ToContainTextAsync("40");
```

The seller's offer appears in the *buyer's* browser without a refresh, then both see the trade.
`Expect(...).ToContainTextAsync` **waits and retries** until the condition is true or a timeout passes
(Playwright's assertion timeout; `NewVisitorAsync` separately gives actions like clicks up to 15
seconds with `SetDefaultTimeout`), instead of failing immediately. That's what makes Playwright tests
stable rather than flaky. Never use `Thread.Sleep` in a browser test.

**A timed game, finished instantly.** [HistoryAndAccountTests.cs](../../tests/Tradeground.E2E/HistoryAndAccountTests.cs#L12-L30):

```csharp
await page.GetByRole(AriaRole.Button, new() { NameRegex = BuyNow() }).ClickAsync();
await Expect(page.GetByText(BoughtOrOwned()).First).ToBeVisibleAsync();

app.Clock.Advance(TimeSpan.FromMinutes(7));
await Expect(page.GetByText(BuyAndHold()).First).ToBeVisibleAsync();
```

Jump the server's clock past the longest time limit, and the browser shows the finish screen with
the buy-and-hold comparison: a 6-minute game tested in about a second.

Notice how elements are found: **by role and name** (`GetByRole(AriaRole.Button, new() { Name = "Up" })`),
the way a person or a screen reader sees the page, not by fragile CSS paths. If an E2E test can't find
your button by its role and label, a screen-reader user probably can't either.

### 2.7 The real bug the E2E tests caught

This is a story worth telling in every interview.

**What happened.** When the Playwright tests were added (commit "Add Playwright end-to-end tests that
play the games in a real browser"), the test
[`A_first_time_player_sees_how_to_play_up_or_down`](../../tests/Tradeground.E2E/PlayTests.cs#L26-L34)
failed:

```csharp
var page = await app.NewVisitorAsync(seenGuides: false);
await page.GotoAsync("/chart");
await Expect(page.GetByRole(AriaRole.Dialog)).ToBeVisibleAsync();
```

The "How to play" dialog never appeared for a new visitor. The commit message said it plainly: the
test "currently fails: it found that new visitors to Up or Down never see the guide."

**The cause.** The old code checked for the guide only on the first render:

```csharp
protected override async Task OnAfterRenderAsync(bool firstRender)
{
    if (firstRender)
    {
        ...
        if (chart is not null)
        {
            await HowTo.ShowFirstTime(HowTo.UpOrDown);
        }
    }
}
```

On the first render the chart is **always** still loading (`OnInitializedAsync` is awaiting the API),
so `chart` is null and the guide is skipped. The first render never happens again. So the guide could
never show.

**The fix** (in the redesign commit) moved the check out of `if (firstRender)` and guarded it with a
flag so it runs once, as soon as a chart is actually on screen
([UpOrDown.razor](../../src/Tradeground.Web/Pages/UpOrDown.razor#L256-L262)):

```csharp
if (chart is not null && !guideChecked)
{
    guideChecked = true;
    await HowTo.ShowFirstTime(HowTo.UpOrDown);
}
```

**Why only E2E caught it.** `HowTo.ShowFirstTime` was correct by itself; a unit test of it would pass.
The bug was in the *timing* between Blazor's lifecycle and an async API call, which only exists when
the real app runs in a real browser. That's the point of the top of the pyramid.

### 2.8 What each layer catches

| Layer | Catches | Example in this repo | Misses |
|---|---|---|---|
| Unit | A rule implemented wrongly | Trade at the taker's price instead of the maker's | Wiring between parts |
| Property / model | Edge cases nobody imagined | A rare order sequence that leaves the book crossed or creates money | Anything outside the simulated domain |
| Integration | Routing, auth headers, JSON shape, DI, SignalR, the clock | Order without a trader key must be 401; a game must finish on time | Real database behaviour, the browser |
| Database | SQL, migrations, constraints, cookies with a real store | Display name unique in any case; cascade delete removes saved games | The browser |
| E2E | The whole journey as a player sees it | The first-time guide never showing; SignalR reaching another browser | Exact rules (too slow to test every case) |
| Hosting/security | Headers and boundaries | CSP never gains `unsafe-inline`; the browser never references the game | |

### 2.9 How to run each layer

```bash
dotnet test                                              # everything (E2E included; DB tests skip without Docker)
dotnet test --filter "Category!=E2E"                     # what CI's first job runs
dotnet test tests/Tradeground.Engine.Tests               # one project
dotnet test --filter "FullyQualifiedName~OrderBookPropertyTests"   # one class
dotnet test --filter "FullyQualifiedName~Trades_execute_at"         # one test
dotnet test tests/Tradeground.E2E                        # browser tests (downloads Chromium the first time)
dotnet test --list-tests                                 # count them: 270
dotnet run -c Release --project benchmarks/Tradeground.Benchmarks   # speed (nightly in CI)
```

The E2E classes carry `[Trait("Category", "E2E")]`, which is what the `--filter` uses.

**Benchmarks are not tests.** [MatchingBenchmarks.cs](../../benchmarks/Tradeground.Benchmarks/MatchingBenchmarks.cs)
times 10,000 and 100,000 realistic orders with BenchmarkDotNet. The README records about 24 ms for
100,000, roughly 4 million orders a second on one laptop core. They run nightly
([nightly.yml](../../.github/workflows/nightly.yml)) because they're slow and would make every pull
request wait.

---

## Your turn

Do these on a branch (`git switch -c practice/tests`). Run the relevant tests after each one.

### Exercise 1 (unit): two new StatsMath tests

Add to [StatsMathTests.cs](../../tests/Tradeground.Api.Tests/Accounts/StatsMathTests.cs):

1. `Playing_only_today_is_a_day_streak_of_one`: `StatsMath.DayStreaks([today], today)` should be `(1, 1)`.
2. `A_rolling_block_must_hold_at_least_one_call`: `StatsMath.RollingAccuracy([true], blockSize: 0)`
   should throw `ArgumentOutOfRangeException`.

Run `dotnet test tests/Tradeground.Api.Tests --filter "FullyQualifiedName~StatsMathTests"`.

<details><summary>Hints</summary>

- Use `var today = new DateOnly(2026, 3, 4);` like the existing tests.
- Shouldly's way to expect an exception: `Should.Throw<ArgumentOutOfRangeException>(() => StatsMath.RollingAccuracy([true], blockSize: 0));`
- Why does it throw? Look at `ArgumentOutOfRangeException.ThrowIfLessThan(blockSize, 1)` in
  [StatsMath.cs](../../src/Tradeground.Api/Accounts/StatsMath.cs).
- Then add two rows to the display-name theory: `[InlineData("Ana_", false)]` (ends with an underscore)
  and `[InlineData("A-1", true)]`. Predict each result from the regex in `DisplayNameValidator` first.

</details>

### Exercise 2 (property): a cancelled order is gone for good

In [OrderBookPropertyTests.cs](../../tests/Tradeground.Engine.Tests/OrderBookPropertyTests.cs), write
a property: after any random session, no order that was successfully cancelled can still be found on
the book.

<details><summary>Hint and answer</summary>

```csharp
[Property(MaxTest = Runs)]
public void A_cancelled_order_is_gone_for_good(int[] ops)
{
    var simulation = Simulate(ops);

    foreach (var cancel in simulation.Steps.OfType<CancelStep>().Where(s => s.Cancelled))
    {
        simulation.Book.FindOrder(cancel.OrderId).ShouldBeNull();
    }
}
```

Now **break the engine on purpose** to watch it fail: in
[OrderBook.cs](../../src/Tradeground.Engine/OrderBook.cs), inside `Cancel`, comment out
`RemoveResting(node);`. Run `dotnet test tests/Tradeground.Engine.Tests`. Look at the failure: FsCheck
reports the shrunk input (a short `ops` array) and how many shrinks it took. The model-based test
fails too. Put the line back.

</details>

### Exercise 3 (integration): only the host can reveal news

[RoomApiTests.cs](../../tests/Tradeground.Api.Tests/RoomApiTests.cs) has `Only_the_host_can_settle_the_round`.
Write `Only_the_host_can_reveal_a_clue`: a player who sends their own trader key as the host key to
`POST /api/rooms/{code}/clues` must get `401 Unauthorized`.

<details><summary>Hint</summary>

Copy the settle test and change the URL to `$"/api/rooms/{room.Code}/clues"`. The check it exercises is
`Secrets.Matches(...)` in `RevealClue` in
[RoomEndpoints.cs](../../src/Tradeground.Api/Endpoints/RoomEndpoints.cs#L239-L249). For a bonus, add a
second assertion that the *real* host key gets `200 OK` (use `room.HostKey`).

</details>

### Exercise 4 (stretch, E2E): an unknown page explains itself

In [PlayTests.cs](../../tests/Tradeground.E2E/PlayTests.cs), write a test that visits `/no-such-page`
and expects the "not found" heading. Run `dotnet test tests/Tradeground.E2E --filter "FullyQualifiedName~PlayTests"`.

<details><summary>Hints</summary>

- The text lives in [App.razor](../../src/Tradeground.Web/App.razor) (the `NotFound` section); check it
  there, since the redesign may reword it.
- `await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "..." })).ToBeVisibleAsync();`
- Why is this worth an E2E test? The server must serve the app for unknown addresses (not a 404 page),
  *and* the Blazor router must show its not-found view. `WebHostingTests` covers the first half; only a
  browser covers both.

</details>

---

## Check yourself

1. Why should most tests be unit tests rather than E2E tests?
2. What's the difference between an example-based test and a property-based test? What is
   "shrinking"?
3. How can a test play a 6-minute Trade Through History game in a second?
4. Why do the database tests use a real PostgreSQL instead of an in-memory fake, and why do they fail
   rather than skip in CI?
5. Why didn't a unit test catch the "guide never shows" bug?

<details><summary>Answers</summary>

1. They're fast and precise: thousands run in seconds and a failure points at one rule. E2E tests are
   slow and a failure could be anywhere, so you keep a few for the journeys only they can check.
2. An example test checks one scenario you chose. A property states a rule that must hold for all
   inputs and the tool generates hundreds of random ones. Shrinking is the tool reducing a failing
   input to the smallest one that still fails.
3. The game clock reads an injected `TimeProvider`. Tests register a `FakeTimeProvider` and call
   `Clock.Advance(...)`, which fires the waiting timers immediately.
4. Fakes don't behave like PostgreSQL (FILTER, unique indexes, cascades, migrations). In CI a skipped
   test would hide a broken setup, so a missing Docker should fail loudly.
5. The guide logic itself was correct. The bug was the timing between the first render and the async
   chart load, which only exists when the real app runs in a real browser.

</details>

---

## Interview questions

**Q1. "How did you test the matching engine?"**

> Three ways. Example tests named as market rules, like "trades execute at the resting order's price"
> and "at the same price the earlier order matches first". Property-based tests with FsCheck, which
> generate hundreds of random order sequences and check invariants after every step: the book is never
> crossed, every order is accounted for, trades respect both limits, no self-trades, and the same input
> always produces the same trades. And a model-based test that runs the optimised book next to a simple
> dictionary model and checks they agree exactly. When a property fails, FsCheck shrinks it to a minimal
> failing sequence.

**Q2. "Tell me about a bug your tests caught."**

> When I added Playwright tests, one checked that a first-time player sees the How to play dialog on
> Up or Down. It failed. The guide check ran only on Blazor's first render, but the chart is always
> still loading then, and the first render never happens again, so the guide could never appear. The
> guide code itself was correct, so no unit test could see it. I moved the check to run once as soon
> as a chart is on screen, and the test went green. It convinced me a few E2E tests are worth their
> cost.

**Q3. "How do you test time-dependent code?"**

> I inject time. The Trade Through History ticker uses .NET's `TimeProvider` and schedules candle n at
> start plus n times the interval. Production gets the system clock; tests register a
> `FakeTimeProvider` and advance it, so a six-minute game plays instantly, deterministically, in both
> the API tests and the browser tests.

**Q4. "How do you keep E2E tests from being flaky?"**

> Playwright's `Expect` assertions wait and retry until a condition is true or a timeout passes, so
> there are no sleeps. Each simulated person gets a fresh browser context with its own storage. The app
> runs on a port the OS picks, so it never clashes. Elements are found by role and accessible name, not
> brittle selectors. And the clock is fake, so timing never depends on how fast the CI machine is.

**Q5. "What's the difference between integration and end-to-end tests in your project?"**

> Integration tests boot the real ASP.NET Core app in memory with WebApplicationFactory and talk to it
> over HTTP and SignalR, often with fakes swapped in for the clock, the results store and sign-in. E2E
> tests run the app on a real port with a real PostgreSQL and drive headless Chromium, so the Blazor
> app actually loads and buttons are actually clicked. Integration tests check the API's contract;
> E2E tests check the player's journey.

---

## Words to know

| Word | Meaning |
|---|---|
| **Testing pyramid** | Many fast unit tests, fewer integration tests, a few slow E2E tests. |
| **Unit test** | Tests one class or function on its own. |
| **`[Fact]` / `[Theory]` + `[InlineData]`** | xUnit: one test / one test run with several data rows. |
| **Arrange, Act, Assert** | Set up, do one thing, check. |
| **Assertion** | A check that fails the test if false (`ShouldBe`). |
| **Property-based testing** | Checking a rule against many generated random inputs. |
| **Invariant** | Something that must always be true (the book is never crossed). |
| **Shrinking** | Reducing a failing random input to a minimal one. |
| **Model-based testing** | Comparing the real system with a simple model of it. |
| **Integration test** | Tests several parts together; here, the real app in memory. |
| **WebApplicationFactory** | Boots an ASP.NET Core app inside the test process. |
| **Test double / fake** | A stand-in for a real dependency (`FakeTimeProvider`, `RecordingGameRecords`). |
| **Testcontainers** | Starts real dependencies (PostgreSQL) in Docker for tests. |
| **Test fixture** | Shared setup for many tests (one container, one browser). |
| **E2E test** | Drives the whole system as a user would; here, with Playwright. |
| **Headless browser** | A real browser with no visible window. |
| **Browser context** | An isolated browser profile: its own cookies and storage. |
| **Flaky test** | Passes or fails at random; usually timing. Auto-waiting assertions prevent it. |
| **Benchmark** | A speed measurement, not a pass/fail test. |
