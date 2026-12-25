# Demo script: showing Tradeground live in an interview

How to demo the project in front of an interviewer: a 60-second pitch, a 2-minute screen demo, a
5-minute walk through the code, answers to likely follow-ups, what to do if the site is asleep, and a
checklist for the day before.

Ground rule: **only show and claim what exists.** If something is on the roadmap (short selling,
Market Maker bots, a Redis backplane, email confirmation), say "that's next" and don't pretend it's done.

Live site: https://tradeground.ashyriver-892f9924.newzealandnorth.azurecontainerapps.io

---

## (a) 60-second elevator pitch

> "Tradeground is a web app that teaches people to trade with real market history and pretend money.
> It's a little illustrated market town where each building is a game. **Up or Down** shows a real crypto
> chart frozen at 'now' and you call the next move. **Trade Through History** replays a real market
> episode, like the 2020 COVID crash, one candle at a time, and you trade through a real order book
> against four computer traders or friends. **Market Maker** is the advanced one: players quote prices to
> each other around a hidden value, which is how trading firms actually make money.
>
> I built it end to end in C# and .NET 10. Underneath is a price-time limit order book I wrote myself,
> about four million orders a second on one core in BenchmarkDotNet. Each room is an actor, one mailbox
> and one worker, so there are no locks. Updates are pushed over SignalR to a Blazor WebAssembly front
> end. There are 270 automated tests, including FsCheck property tests and Playwright tests where two
> browsers trade live, and it deploys to Azure with no stored passwords. Can I show you?"

Stop there. Let them pick what to dig into.

---

## (b) 2-minute screen demo

**Setup before you share your screen:** the site is already warm (see section e), you're signed in to
your demo account, and these tabs are open in this order:

1. Home page `/`
2. `/chart` (Up or Down)
3. `/market-maker`
4. `/history`
5. `/me` (dashboard)

Close the "How to play" dialog in each tab before the call if it pops up (it shows automatically to
first-time visitors).

| Time | Click | Say |
|---|---|---|
| 0:00 | **Tab 1, home page.** Hover over the town. | "This is Market Town. Every building is a game: the weathervane tower is Up or Down, the clock tower museum is Trade Through History, the exchange booth is Market Maker, the noticeboard is the leaderboard and the house is your dashboard. Light and dark follow the system setting." |
| 0:15 | **Tab 2, Up or Down.** Click a timeframe tab (1m, 15m, 1h, 4h), then **Up** or **Down** (arrow keys work too). | "One real chart, stopped at 'now'. The tabs zoom in and out on the *same* moment. The server holds the future candles until I call, so there's nothing in the browser to peek at. Prices are an index where now is 100, so you can't recognise the market." After the call: "Now it replays the future and reveals the market and dates." Click **Next chart** only if there's time. |
| 0:40 | **Tab 3, Market Maker.** Click **Host Ten Dice**. Copy the six-character code. Open two new tabs at `/play/CODE` and click **Join the game** in each. | "The host puts this on a big screen; players join on their phones. Each player privately sees one of ten hidden dice; the contract settles at their sum." |
| 0:55 | **Player tab A:** Sell, Limit, quantity 3, price 40, submit. **Player tab B:** point at the order book. | "That offer appeared in the other player's book instantly, pushed over SignalR, no refresh." |
| 1:05 | **Player tab B:** Buy, Market, quantity 3, submit. Point at the trade tape in both tabs. | "Matched at 40, the resting order's price, through my matching engine. Both screens see the trade." |
| 1:15 | **Host tab:** **Reveal a die**, then **End the round** (click twice to confirm). | "The host reveals news, then settles. Every position closes at the true value. The P&L across players sums to zero, and a property test checks that on random games." |
| 1:30 | **Tab 4, Trade Through History.** Choose **Against computer traders**, 2 minutes, then **Start trading**. Buy with **½** of the money at market. | "A real past market, one candle at a time. I'm trading through a real order book: a house market maker quotes a ladder of prices, so a big order gets slippage. The four townsfolk trade too: Holly Holder buys and holds, Trend Tom follows a moving average, Panic Pete buys rises and sells drops, Dip Dana buys dips. At the end it reveals which market and year it was, and whether I beat buy-and-hold." Point at **Everyone's trades**. |
| 1:50 | **Tab 5, dashboard (`/me`).** | "Accounts are optional. Signed in, every call and game is saved to PostgreSQL. This is my house: the streak lantern, the activity calendar, accuracy by timeframe against the 50% coin-flip line, and past games against buy-and-hold." |
| 2:00 | Stop sharing or go back to the home page. | "Happy to go into any of that in the code." |

Notes:

- A 2-minute history game won't finish inside a 2-minute demo. If you want to show the reveal, start
  a game in tab 4 about two minutes before the demo, buy at the start, and it will be at "The market
  has closed" when you get there. Otherwise show it running and mention the reveal; the screenshot
  `docs/screenshots/history-finish.png` is your backup.
- Two player tabs in the same browser work: player seats live in each tab's sessionStorage, the host's
  in localStorage.
- Never say Market Maker has bots. It doesn't yet; the computer traders are in Trade Through History.

---

## (c) 5-minute technical deep dive

Open the repo in your editor before the call. Search by the names below (Ctrl+F or "Go to symbol")
rather than relying on line numbers, which move.

**1. The matching engine (about 90 seconds).** `src/Tradeground.Engine/OrderBook.cs`

- The class comment and the three fields `_bids`, `_asks`, `_ordersById`: two `SortedDictionary`s
  (red-black trees; bids use a reversed comparer so the best price is first), a FIFO `LinkedList` per
  price level, and a dictionary from order id to list node for O(1) cancel once found.
- `Submit`: validate, then walk the opposite side best price first while the order `Crosses`; a market
  order's remainder is cancelled ("market orders never rest"), a limit order's remainder goes to `Rest`.
- `MatchAgainstLevel`: FIFO within a level (time priority), trades at `level.Price` (the resting
  order's price), and the self-trade prevention block that cancels the trader's own resting order.
- Say: "It's deliberately not thread-safe. One thread owns each book, which is the next file."

**2. The actor (about 60 seconds).** `src/Tradeground.Api/Rooms/RoomActor.cs`

- `Actor<TRoom>`: a bounded `Channel<Action>` with `MailboxCapacity = 1_000`, `SingleReader = true`.
- `Ask<T>`: wraps the work in a `TaskCompletionSource`, `TryWrite`s it, and throws `RoomBusyException`
  if the mailbox is full.
- `RunAsync`: the single worker loop. Only it touches the room, so no locks.
- Then `src/Tradeground.Api/Program.cs`: the middleware that turns `RoomBusyException` into 503 with
  `Retry-After` (search "RoomBusyException").
- Say: "It's generic, so Market Maker's `GameRoom` and Trade Through History's `HistoryRoom` share it."

**3. From request to everyone's screen (about 60 seconds).**

- `src/Tradeground.Api/Endpoints/RoomEndpoints.cs`, `PlaceOrder`: `room.Ask(...)` runs the order on
  the actor, then `SendAsync(MarketEvents.BookUpdated, ...)` and `MarketEvents.TradesExecuted` to the
  room's group.
- Inside the actor, `src/Tradeground.Game/GameRoom.cs`: `Submit` calls `CheckRisk` (worst case: current
  position plus every open order on the same side plus the new one, against the position limit), and
  trades go to `src/Tradeground.Game/Ledger.cs` `Apply`, which is double entry: buyer's cash down,
  seller's cash up by the same notional.
- `src/Tradeground.Api/Hubs/MarketHub.cs`: `Subscribe` joins the group from `GroupFor(code)` and returns
  the current book snapshot so the client starts in sync; `SubscribeHistory` does the same for history
  rooms.
- Client side, `src/Tradeground.Web/Pages/Room.razor`: search `HubConnectionBuilder`
  (`WithAutomaticReconnect`, the `hub.On` handlers) and `MarketEvents.Subscribe`.

**4. A property test (about 60 seconds).** `tests/Tradeground.Engine.Tests/OrderBookPropertyTests.cs`

- `Book_is_never_crossed`: FsCheck generates a random `int[]` that becomes a sequence of orders and
  cancels; after every step best bid is below best ask.
- `Book_matches_a_simple_model_of_resting_quantity`: the model-based test, the real book against a
  plain dictionary of order id to remaining quantity.
- `Same_orders_always_produce_the_same_trades`: determinism.
- Then `tests/Tradeground.Game.Tests/GameRoomPropertyTests.cs`,
  `Money_and_contracts_are_conserved_and_limits_hold`: random games, total cash and contracts never
  change, limits hold. (History has `Cash_and_units_are_conserved_and_players_never_go_negative` in
  `tests/Tradeground.Game.Tests/HistoryRoomPropertyTests.cs`.)
- Say: "If one fails, FsCheck shrinks it to the smallest failing sequence."

**5. CI and deploy (about 60 seconds).** `.github/workflows/ci.yml`

- Four jobs: `test` (build with warnings as errors, then unit, property, integration and database
  tests), `e2e` (Playwright in Chromium), `docker` (image tagged with the commit SHA), and `deploy`,
  which `needs: [docker, e2e]` and only runs on a push to `main`.
- In `deploy`: `id-token: write` and the "Sign in to Azure" step with only client, tenant and
  subscription ids (no secret), "Apply infra/main.bicep with the new image", and "Check the live site
  answers", which polls `/health` for up to a minute.
- `infra/github-access.bicep`: the federated credential whose `subject` ties the token to this repo's
  `production` environment.
- `infra/main.bicep`: `minReplicas: 0`, `maxReplicas: 1`, and the `/health` probes. Say why one
  replica: rooms live in memory.

---

## (d) "If they ask X, open Y"

| If they ask... | Open | Point at |
|---|---|---|
| How does matching work? | `src/Tradeground.Engine/OrderBook.cs` | `Submit`, `MatchAgainstLevel`, `Crosses` |
| What's the complexity? | `src/Tradeground.Engine/OrderBook.cs` | Class comment; `_bids`/`_asks`/`_ordersById`; `RemoveResting` |
| How fast is it, and how did you measure? | `benchmarks/Tradeground.Benchmarks/MatchingBenchmarks.cs` | `Setup`, `SubmitAllOrders`; README "Matching engine speed". It's throughput, not latency percentiles. |
| How do you handle concurrency? | `src/Tradeground.Api/Rooms/RoomActor.cs` | `Actor<TRoom>`, `Ask<T>`, `RunAsync` |
| What if a room is flooded? | `src/Tradeground.Api/Program.cs`, `src/Tradeground.Api/Security/RateLimits.cs` | `RoomBusyException` middleware (503); `AddRateLimits` (429) |
| How do you make sure money isn't created or lost? | `src/Tradeground.Game/Ledger.cs`, `tests/Tradeground.Game.Tests/GameRoomPropertyTests.cs` | `Apply`; `Money_and_contracts_are_conserved_and_limits_hold` |
| What are your pre-trade risk checks? | `src/Tradeground.Game/GameRoom.cs`, `src/Tradeground.Game/History/HistoryRoom.cs` | `CheckRisk` in both |
| How do the computer traders work? | `src/Tradeground.Game/History/ComputerTraders.cs`, `HistoryRoom.cs` | Each bot's `Decide`; `Advance` runs `QuoteHouse`, `TriggerStops`, `RunBots` |
| How do you show slippage? | `src/Tradeground.Game/History/HistoryRoom.cs` | `QuoteHouse`: ten levels each side, widening by basis points |
| How do you test time? | `src/Tradeground.Api/History/HistoryTicker.cs`, `tests/Tradeground.Api.Tests/HistoryApiTests.cs` | `TimeProvider` in the constructor, "start + n x interval"; `Candles_arrive_on_the_clock_and_the_future_is_never_sent_early` |
| How do you stop cheating from the browser? | `tests/Tradeground.Web.Tests/WebTests.cs`, `tests/Tradeground.Api.Tests/HistoryApiTests.cs` | `The_browser_app_never_ships_the_game_logic`; `Nothing_identifies_the_market_until_the_game_is_over` |
| How does real time work? | `src/Tradeground.Api/Hubs/MarketHub.cs`, `src/Tradeground.Web/Pages/Room.razor` | `Subscribe`, `GroupFor`; `HubConnectionBuilder`, `Reconnected` |
| Show me an end-to-end test. | `tests/Tradeground.E2E/PlayTests.cs` | `Two_players_in_a_market_maker_room_trade_with_each_other_live` |
| How is sign-in secured? | `src/Tradeground.Api/Accounts/AccountEndpoints.cs`, `AccountSetup.cs` | `Login` and `DecoyHash` (same timing for unknown email, wrong password, locked); `AddAccounts` |
| How do you deploy without secrets? | `.github/workflows/ci.yml`, `infra/github-access.bicep` | `id-token: write`, "Sign in to Azure"; the federated credential `subject` |
| How would you scale it? | `infra/main.bicep` | `maxReplicas: 1`. Answer: Redis backplane plus routing each room to one server; not built yet. |

(That's sixteen; the last one is the question you'll get most.)

Also handy: `src/Tradeground.Api/Accounts/DashboardEndpoint.cs` (`Get`, "at most eleven small
statements") if they ask about SQL, and `src/Tradeground.Api/Records/GameRecords.cs` (`IGameRecords`,
`NoGameRecords`) if they ask why accounts are optional.

---

## (e) If the live site is cold-starting

The app scales to zero when nobody is playing (`minReplicas: 0`), so the first request after a quiet
spell wakes a container. Expect roughly 10 to 15 seconds; a loading screen covers it.

- **A minute or two before the interview,** open `/health` on the live site
  (`https://tradeground.ashyriver-892f9924.newzealandnorth.azurecontainerapps.io/health`). When it says
  `Healthy`, load the home page and each demo tab once.
- **Keep it awake:** with the tabs open and connected, it won't scale down. If there's a long chat
  before the demo, refresh one tab or `/health` just before sharing.
- **If it's still waking when you share:** say so plainly and use the time. "It scales to zero to stay
  on free tiers, so the first visit wakes a container. While it does: I used a chiseled image and
  ReadyToRun compilation to cut that time down." Then carry on when it loads.
- **If it's down or the network fails:** run it locally (`dotnet run --project src/Tradeground.Api`,
  then http://localhost:5080, guests only, no dashboard) or walk through the screenshots in
  `docs/screenshots/`. Have one of these ready before every interview.

---

## (f) Pre-interview checklist

The day before:

- [ ] Re-read the pitch out loud with a timer: under 60 seconds.
- [ ] Do the 2-minute demo twice, timed, on the live site.
- [ ] Demo account is signed in (sign-in lasts 14 days, sliding) and has a dozen or so Up or Down calls
      and at least one finished Trade Through History game, so the dashboard isn't empty. Use a display
      name you're happy for an interviewer to see.
- [ ] `git pull` on main; the latest CI run is green (so the live site is the latest version).
- [ ] `dotnet test` passes locally, and `dotnet run --project src/Tradeground.Api` works as a fallback.
- [ ] Editor open on the repo, with the five deep-dive files ready in tabs.
- [ ] Re-check the numbers you'll quote against `docs/course/13-interview-prep.md` Part 1 (270 tests,
      about 4 million orders a second, 120 chart moments, 10 episodes). Don't quote numbers the repo
      doesn't measure: latency percentiles, user counts, coverage, cold-start time after tuning.

An hour before:

- [ ] Close unrelated tabs, mute notifications, hide bookmarks with anything personal on them.
- [ ] Zoom the browser and editor to about 125% so text is readable over screen share.
- [ ] Decide light or dark mode and stick to it.

Two minutes before:

- [ ] Open `/health`, wait for `Healthy`.
- [ ] Open the five demo tabs; dismiss any "How to play" dialogs.
- [ ] Optional: start a 2-minute Trade Through History game against the computer traders and buy, so
      the reveal is ready when you reach it.

After the demo, be ready for "What would you do next?": short selling in Trade Through History, email
confirmation and password reset, Market Maker bots and a round timer, and a Redis backplane so rooms can
run on more than one server. All four are on the roadmap, none are built.
