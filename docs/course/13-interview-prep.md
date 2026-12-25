# Lesson 13: Interview prep: telling the Tradeground story

> About 30 minutes to read, then practise out loud. Previous: [12 Git, CI, Docker and Azure](12-git-ci-docker-azure.md) ·
> [Course index](README.md)

## In one sentence

This lesson turns everything you've learned into things you can *say*: a pitch, resume bullets with
numbers you can defend, five STAR stories, thirty likely questions with model answers, and a mock
interview to rehearse with a friend.

How to use it:

1. Read the pitch and bullets, then rewrite them in your own words. Interviewers can tell when
   someone is reciting.
2. Learn the **numbers table** below, including *where each number comes from*. If you can't say
   where a number comes from, don't use it.
3. Practise the STAR stories out loud, with a timer: 90 seconds to 2 minutes each.
4. Do the mock interview with a friend (or record yourself) at least twice.

---

## Part 1: Numbers you can defend

Every number here is checked against the repo. Before an interview, re-run the ones you can.

| Claim | Exact figure | Where it comes from | How to re-check |
|---|---|---|---|
| Matching engine speed | 100,000 realistic orders in about 24 ms, roughly **4 million orders a second**, on one laptop core; about 540 bytes allocated per order | README "Matching engine speed", measured with BenchmarkDotNet | `dotnet run -c Release --project benchmarks/Tradeground.Benchmarks` |
| Automated tests | **270** (Engine 23, Game 79, Api 86, Web 76, E2E 6) | Lesson 10 | `dotnet test --list-tests` |
| Test layers | Unit, property-based (11 properties, one model-based), integration, database (21 tests on real PostgreSQL), end-to-end (6 Playwright tests) | Lesson 10 | Read the test projects |
| Up or Down data | **120 chart moments**: BTC, ETH, BNB and XRP on ten months from 2019 to 2026, each on 5 aligned timeframes (1m to 4h) | README; `crypto-moments.json` has 120 moments | Count `moments` in `src/Tradeground.Game/Charts/crypto-moments.json` |
| Trade Through History data | **10 historical episodes** (7 crypto, 3 forex from Federal Reserve data) | README; `history-scenarios.json` has 10 scenarios | Count `scenarios` in that file |
| Games | 3 (Up or Down, Trade Through History, Market Maker) | README | |
| Dashboard queries | At most **11** SQL statements, whatever the history size | Comment in `DashboardEndpoint.cs` | Lesson 08, exercise 3 |
| Deployment secrets | **Zero** stored cloud or database passwords (OIDC + managed identity) | `infra/`, `ci.yml` | Lessons 11 and 12 |
| Hosting cost | Designed to run on free allowances: scale to zero, 0.25 vCPU, B1ms PostgreSQL, free registry | README, `infra/` | Lesson 12 |
| Cold start before tuning | About 14 seconds to wake after idling (before the chiseled image and ReadyToRun) | Commit message of the cold-start commit | `git show 5ae819d` |
| Room mailbox | Bounded at 1,000 work items; full → HTTP 503 with Retry-After | `RoomActor.cs`, `Program.cs` | |

Things **not** to claim, because the repo doesn't measure them: latency percentiles, number of users,
the cold-start time *after* tuning, code coverage percentage.

---

## Part 2: The pitch

### The 30-second version

> "Tradeground is a web app that teaches people to trade with real market history and pretend money.
> There are three games, from reading a price chart to running a market-making booth against friends.
> I built it end to end in C#: an order-matching engine that does about four million orders a second,
> real-time multiplayer with SignalR, a Blazor front end, optional accounts on PostgreSQL, 270
> automated tests including real-browser tests, and a deployment to Azure with no passwords anywhere."

### The 2-minute version

> "Tradeground is a playground for learning to trade. It uses real market history and pretend money,
> and it has three games. **Up or Down** shows you a real crypto chart frozen at 'now' and you call the
> next move. **Trade Through History** replays a real market episode, like the 2020 COVID crash, one
> candle at a time, and you buy, sell and set stop-losses through a real order book against computer
> traders or friends. **Market Maker** is the advanced one: players quote prices to each other on a live
> order book around a hidden value, which is how trading firms actually make money.
>
> Technically, the heart is a **limit order book matching engine** I wrote in pure C#: price-time
> priority, trades at the resting order's price, self-trade prevention, and integer money throughout.
> It matches about four million orders a second on one core. Each game room is an **actor**: one
> mailbox and one worker, so there are no locks and orders are processed in a strict order, with
> backpressure when a room is flooded. Live updates go over **SignalR**, and the front end is **Blazor
> WebAssembly**, so the browser and server share the same contract types. The browser never receives
> the answers: it can't even reference the game code, and a test enforces that.
>
> I cared a lot about quality: **270 automated tests** across unit, property-based tests with FsCheck,
> integration tests with a fake clock, database tests on real PostgreSQL with Testcontainers, and
> Playwright tests where two browsers trade with each other live. Those browser tests caught a real bug
> where new players never saw the tutorial.
>
> It's deployed on **Azure Container Apps** with Bicep, and the pipeline signs in with OpenID Connect,
> so there are no stored passwords; the app reaches PostgreSQL with a managed identity. It scales to zero
> and runs on free tiers. Next, I'd like to add short selling and scale it beyond one server with a
> Redis backplane."

Tips: pause after each paragraph and watch the interviewer. If they lean in on something, stop and go
deeper there. The pitch is a menu, not a speech.

---

## Part 3: Resume bullets

Pick 4 to 6 for a one-page resume; tailor the order to the role (engine first for trading firms,
testing first for QA roles, security and deployment first for banks).

- Built **Tradeground**, a full-stack trading-education web app in **C# / .NET 10** (ASP.NET Core
  minimal APIs, SignalR, Blazor WebAssembly) with three real-time games, deployed on **Azure**.
- Designed a **price-time priority limit order book** matching engine (sorted price levels, FIFO
  queues, O(1) cancel by id, integer money, self-trade prevention) that matches **~4 million orders/s**
  on one core (BenchmarkDotNet).
- Wrote **270 automated tests** across five layers (xUnit unit tests, **FsCheck property-based and
  model-based** tests, integration tests with a fake clock, **Testcontainers** PostgreSQL tests and
  **Playwright** end-to-end tests); the browser tests caught a real bug that hid the tutorial from
  every new player.
- Made multiplayer rooms **lock-free with an actor per room** (bounded channel, single worker, HTTP 503
  backpressure), shared by two games and pushed live over **SignalR**.
- Built a **passwordless CI/CD pipeline**: GitHub Actions → multi-stage chiseled Docker image →
  GitHub Container Registry → Azure Container Apps via **OIDC** and **Bicep** infrastructure as code;
  the app signs in to PostgreSQL with a **managed identity**. Scales to zero on free tiers.
- Added optional accounts with **ASP.NET Core Identity, EF Core and PostgreSQL**: PBKDF2 hashing,
  lockout, per-IP rate limiting, timing-safe sign-in, HttpOnly SameSite=Strict cookies, and a player
  dashboard computed in at most **11 SQL queries** regardless of history size.
- Built the market data from **120 real crypto chart moments** and **10 historical episodes** (Binance
  public data, Federal Reserve FX rates), keeping future prices on the server so the browser never
  receives the answers (enforced by a test).
- Shipped a strict **Content Security Policy** (no inline scripts or styles), keyboard and
  screen-reader support, a colour-blind-safe palette and reduced-motion support.

---

## Part 4: STAR stories

**STAR** = **S**ituation (the context), **T**ask (what you had to do), **A**ction (what *you* did,
the longest part), **R**esult (what happened, ideally with a number or a lesson). Aim for about 90
seconds each.

### Story 1: The first deploy failed (debugging, cloud, persistence)

- **S:** I'd built a deploy pipeline from GitHub Actions to Azure Container Apps that signs in with
  OpenID Connect, so no password is stored. The first push to main failed at the Azure sign-in step.
- **T:** Find out why Azure rejected the pipeline, and fix it properly rather than falling back to a
  stored secret.
- **A:** The error was AADSTS700213: no federated identity record matched the token's subject. I
  compared the token's subject claim with the federated credential I'd defined in Bicep. GitHub's
  subject identified the repository by the owner's and repository's numeric IDs as well as their names,
  while my credential used only the names, and the match has to be exact. I looked up the IDs with the
  GitHub CLI, changed the parameter in `github-access.bicep`, applied it, and merged it as a pull request
  with a message explaining why.
- **R:** The next deploy signed in and has worked since. It's also more secure: a repository deleted and
  re-created by someone else under the same name can't match. I learned to debug identity problems by
  comparing claims exactly, and to make infrastructure fixes in code, not in the portal.

### Story 2: A browser test caught a real bug (testing, ownership)

- **S:** Up or Down shows a "How to play" guide automatically to first-time players. Unit and API tests
  were all green.
- **T:** I was adding Playwright end-to-end tests that play the games in a real browser.
- **A:** One test opened Up or Down as a brand-new visitor and expected the guide dialog. It failed. I
  traced it to the Blazor lifecycle: the guide check ran only on the first render, but the chart is always
  still loading from the API at that moment, and the first render never happens again. So the guide
  could never appear. I committed the failing test first, so the bug was recorded, then moved the check
  to run once as soon as a chart is actually on screen.
- **R:** The test passed, and every new player now gets the tutorial. It showed me why a few slow,
  realistic tests are worth it: the guide code itself was correct, so no unit test could have caught a
  timing bug between components.

### Story 3: Designing the actor model (concurrency, design trade-offs)

- **S:** Market Maker rooms take orders from many players at once, over HTTP and SignalR, on different
  threads. An order book must process orders in a strict sequence.
- **T:** Make rooms safe under concurrency without locks scattered through the game logic.
- **A:** I used the actor model: each room has a bounded `Channel` as its mailbox and a single worker
  task that runs work items one at a time. Requests call `Ask`, which queues a function and awaits its
  result. Only the worker touches the room, so the order book and ledger need no locks and the same
  orders always produce the same trades. The mailbox is bounded at 1,000 items, so a flood fails fast
  with a 503 and Retry-After instead of growing memory. Later I made it generic, `Actor<TRoom>`, so Trade
  Through History reused the same tested code.
- **R:** No locks in the game logic, deterministic matching that property tests can check, and
  backpressure. The trade-off is that state lives in one process, which is why the app runs one replica;
  scaling out would need a Redis backplane and per-room routing.

### Story 4: Choosing integer money (correctness, domain knowledge)

- **S:** A trading game moves money on every trade, and the dashboard shows returns as percentages.
- **T:** Make sure money is never created, lost or rounded wrongly.
- **A:** Prices, cash and quantities are integers end to end: cents and ticks stored as `long`, and
  `bigint` columns in PostgreSQL. Binary floating point can't represent 0.1 exactly, so sums drift.
  Where I need a percentage I use `decimal`, computed from whole cents, rounded once for display. Every
  trade goes through a double-entry ledger, so cash only moves between accounts. Then I wrote FsCheck
  property tests that play random sessions and assert total cash and total position never change and
  settlement profit and loss sums to zero.
- **R:** Hundreds of random sessions per test run, and the invariants have held. It's the kind of
  guarantee a bank or trading firm cares about, and I can show the test that proves it.

### Story 5: Keeping accounts optional (architecture, pragmatism)

- **S:** I added accounts so players can save stats and appear on leaderboards. But guests should still
  play everything, and I didn't want local development or most tests to need a database.
- **T:** Add a database without making the games depend on it.
- **A:** The games report results through an `IGameRecords` interface. With no connection string, a
  `NoGameRecords` null object is registered that does nothing, and the account endpoints answer "accounts
  are off" clearly. With a connection string, one extension method switches on Identity, the cookie, rate
  limits and EF Core, and replaces the null object with `EfGameRecords`. Saving is best effort and happens
  after the game's critical section, so a slow or broken database never breaks a game.
- **R:** The app runs identically with or without a database; integration tests swap in a recording fake
  to check what gets saved; and in production a database outage only pauses stats. It's dependency
  inversion in practice, not just in theory.

Bonus story if asked about code review: a review found three issues, including that a locked-out
sign-in answered without hashing, so its speed revealed the account existed. I fixed it by doing the same
decoy work there (lesson 11).

---

## Part 5: Thirty likely questions, with model answers

Model answers are a starting point. Shorten them, and always be ready for "why?" and "what would you do
differently?".

### Trading firms (Optiver, IMC-style questions, and NZ trading desks)

**1. What is a limit order book, and how does your matching work?**

> A limit order book holds resting buy orders (bids) and sell orders (asks) at different prices. A new
> order is matched against the best opposite price first; at the same price, the earliest order goes
> first: price-time priority. Trades happen at the resting order's price, because the maker set it and
> the taker accepted it. A limit order that doesn't fully fill rests; a market order never rests, its
> remainder is cancelled. And a trader can never trade with themselves: if they'd hit their own order, my
> engine cancels the resting one.

**2. What data structures did you use, and what are the complexities?**

> Bids and asks are each a `SortedDictionary` from price to a price level, a red-black tree, so finding
> or adding a level is O(log P) in the number of price levels and the best price is the first entry.
> Each level is a FIFO linked list of orders, and a dictionary maps order id to its list node, so cancel
> is O(1) once found, plus removing an empty level. With prices on a bounded tick grid I could use an
> array indexed by tick for O(1) level access, which is what many real engines do.

**3. How would you make it faster?**

> I'd measure first; BenchmarkDotNet already shows about 540 bytes allocated per order. I'd cut
> allocations: pool order objects, avoid LINQ and lists on the hot path, use structs. Swap the tree for
> an array over the tick range. Keep it single-threaded per book, which avoids locks entirely, and put a
> fast queue in front, LMAX Disruptor-style. And I'd measure latency percentiles, not just throughput,
> since tail latency matters more for trading.

**4. Why integers for money?**

> Binary floating point can't represent values like 0.1 exactly, so sums drift and comparisons fail.
> Everything is an integer number of cents or ticks in `long`, `bigint` in the database. Percentages use
> `decimal` computed from whole cents. And a double-entry ledger plus property tests check that cash is
> conserved on random sessions.

**5. How do you handle concurrency?**

> The book itself is deliberately not thread-safe. Each room is an actor: a bounded channel and one
> worker that runs requests one at a time, so the game logic needs no locks and processing order is
> strict and deterministic. If the mailbox is full, requests get a 503 with Retry-After: backpressure.

**6. Why is determinism important, and how do you ensure it?**

> If the same inputs always give the same outputs, you can replay and debug incidents, and you can test
> properties reliably. The engine has no randomness or clock inside; Market Maker rounds use a seeded
> SplitMix64 generator so they're reproducible; and a property test checks that the same order sequence
> always produces the same trades.

**7. What does a market maker do, and what risks does it face?**

> It quotes a bid and an ask at the same time and earns the spread when both get hit, like an airport
> currency booth. The risks are adverse selection, meaning trading with someone who knows more (in my
> game, a player whose dice tell them the true value), and inventory risk, ending up with a big position
> when the price moves. My Market Maker game has hidden values, private clues and position limits so
> players feel exactly those risks.

**8. What is slippage, and how does your game show it?**

> Slippage is getting a worse average price than the best quote because a big order eats through several
> price levels. In Trade Through History the house market maker quotes a ladder of prices around the
> historical price, so a large buy pays more for the later units. Stop-losses become market sells, so in
> a crash they can fill below the trigger, which is a real lesson about gaps.

### Fintech and banks (ANZ, ASB, BNZ, Westpac, Xero-style questions)

**9. How do you guarantee money is never created or lost?**

> Double-entry bookkeeping: every trade debits one account and credits another by the same amount, so
> totals never change. Money is integer cents. FsCheck property tests play hundreds of random sessions
> and assert, after every step, that total cash equals starting cash times players, total position is
> zero, nobody goes negative in Trade Through History, and settlement P&L sums to zero.

**10. What are pre-trade risk checks?**

> Checks before an order reaches the book. In Market Maker I compute the worst case: the current position
> plus all open orders on the same side plus the new order, and reject it if that could exceed the
> position limit. In Trade Through History, players can't commit cash they don't have or sell units that
> are already committed to other orders. Rejecting up front is safer than unwinding afterwards.

**11. How do you store and protect passwords?**

> ASP.NET Core Identity hashes them with salted PBKDF2. I require a 10-character minimum with no
> composition rules, following NIST, cap at 128 characters, lock accounts for 15 minutes after five wrong
> tries, rate-limit password endpoints per IP, and give the same message and timing for unknown email,
> wrong password and locked account.

**12. How do you manage secrets?**

> I avoided having them. The pipeline uses OIDC to get short-lived Azure tokens, so GitHub stores only
> identifiers. The app uses a managed identity to get Entra tokens it presents as the PostgreSQL
> password, and password sign-in is disabled on the server. The image is public because it contains no
> secrets; configuration comes from environment variables.

**13. What would you add for auditability in a regulated setting?**

> Right now finished results are saved, but live room state is in memory. I'd record every order, cancel
> and trade as an append-only event log, which also lets you rebuild any room by replaying it, since the
> engine is deterministic. Add structured logs with correlation ids, who-did-what records for account
> actions, and retention rules. I removed paid log storage to stay on the free tier, so that's a
> conscious trade-off I'd reverse for a real product.

**14. What happens if the database goes down?**

> Games keep working: saving results is best effort, off the game's critical path, and failures are
> logged. EF Core retries transient failures. Signing in and the dashboard would fail with a clear error.
> The trade-off is that stats from that window are lost; for a real product I'd queue them for retry.

**15. How do you handle personal data?**

> Collect as little as possible: guests get random seat keys and generated names; accounts store an
> email, a display name and game results. Emails are never shown to other players; leaderboards use
> display names. Deleting an account needs the password and cascades in the database to every saved game.
> That lines up with data-minimisation principles such as those in New Zealand's Privacy Act.

### Full-stack roles

**16. Walk me through the architecture.**

> Five projects. The Engine is a pure order book. The Game has rules, ledger and market data. Contracts
> are the request and response types shared by server and browser. The API is ASP.NET Core minimal APIs
> plus a SignalR hub, an actor per room, a clock for timed games, and optional accounts on PostgreSQL.
> The Web project is Blazor WebAssembly, served by the API from one container on one origin. REST for
> actions, SignalR for pushes.

**17. Why Blazor and not React?**

> One language and shared contract types: a renamed field is a compile error on both sides. The
> component model is close to React's. The cost is a bigger first download for the .NET runtime, which I
> cover with a loading screen. For a JavaScript team I'd choose React or Next.js.

**18. How does the real-time part work?**

> Clients connect to a SignalR hub and join a room group; the server pushes book updates, trades, news
> and settlement events. Clients subscribe first and then fetch the current state, so nothing falls in
> the gap, and they re-sync after reconnecting. Actions still go over REST, which keeps them simple to
> validate and test.

**19. How do the front end and back end stay in sync?**

> They share the Contracts project. The browser uses a source-generated JSON context so serialisation
> survives trimming, and enums travel as strings on both sides, so reordering an enum can't break the
> wire format.

**20. How do you handle errors in the UI?**

> The API returns ProblemDetails or validation problems with errors per field. The browser's API client
> never throws: it returns a result with either data or a readable message, and forms show each error
> under its field, linked with `aria-describedby` for screen readers.

**21. How would you scale it horizontally?**

> State is in memory, so today it runs one replica. To scale out: a Redis backplane so SignalR messages
> reach clients on every server; route each room to one server (sticky by room code) or move room state
> to a shared store; and run database migrations as a separate deploy step instead of at startup. The
> docker-compose file already starts Redis for that next step.

**22. Why did you write your own account endpoints instead of `MapIdentityApi`?**

> So every rule is visible and testable in one file: exactly what's validated, what each error says, and
> what's never revealed, like whether an email exists. Identity still does the hard parts, hashing and
> lockout.

**23. How did you design the database and keep queries fast?**

> Users, chart calls and history results, with foreign keys that cascade on delete and a unique index on
> the normalised display name. The dashboard filters by user id first, with composite indexes on
> (user_id, at) and (user_id, finished_at), and lets PostgreSQL aggregate with GROUP BY and COUNT FILTER.
> It's a fixed handful of statements no matter how much history a player has, and ranks are computed by
> counting players ahead rather than sorting everyone.

### Testing and QA roles

**24. What's your testing strategy?**

> A pyramid. Most tests are fast unit tests named as rules. Property-based tests cover the invariants
> where edge cases hide. Integration tests boot the real app in memory with fakes for the clock and the
> results store. Database tests run on real PostgreSQL via Testcontainers. A handful of Playwright tests
> cover journeys only a browser can: the app loading, two players trading live, sign-up to dashboard. 270
> in total, all in CI, and deploy waits for them.

**25. What is property-based testing? Give an example.**

> Instead of hand-picked examples, you state a rule that holds for every input, and the tool generates
> hundreds of random inputs. For my order book: after every step of a random order flow, the best bid is
> below the best ask. If it fails, FsCheck shrinks the input to a minimal failing sequence.

**26. What is model-based testing?**

> Running the real system next to a deliberately simple model and checking they agree. My optimised book
> is compared with a plain dictionary of order id to remaining quantity on random sessions: the open order
> count and every order's remaining quantity must match exactly.

**27. How do you test code that depends on time?**

> Inject the clock. The game ticker takes a `TimeProvider`; tests register a `FakeTimeProvider` and call
> `Advance`, so a six-minute game finishes instantly and deterministically, in API tests and browser
> tests.

**28. How do you avoid flaky tests?**

> No sleeps: Playwright assertions auto-wait. Fresh browser contexts and a fresh database per test, so no
> shared state. The app binds to a port the OS picks. Elements are found by role and accessible name. And
> the clock is fake, so the CI machine's speed doesn't matter. Database tests skip locally without Docker
> but fail loudly in CI, so they can't silently stop running.

**29. Tell me about a bug your tests found.**

> Use Story 2: the first-time guide that could never appear because it was checked only on the first
> render, before the chart had loaded.

**30. What don't your tests cover, and what would you add?**

> Load testing: I measure engine throughput but not the whole server under many concurrent players, so
> I'd add a k6 or NBomber test against a room. Automated accessibility checks, like axe in the Playwright
> tests. Mutation testing, to check the tests would notice small code changes. Coverage is collected in CI
> but there's no threshold. And contract tests if a separate client ever used the API.

---

## Part 6: "What would you do next?"

Interviewers ask this to see if you understand the limits of what you built. Three strong answers:

**Horizontal scaling with a Redis backplane.**

> "Rooms live in one server's memory, so I cap it at one replica. Next I'd add the Azure SignalR Service
> or a Redis backplane so a message published on one server reaches clients connected to any server, and
> route each room's requests to the server that owns it, by room code. Longer term, persist room events
> so any server can rebuild a room. Migrations would move to a separate deploy step. The local
> docker-compose already runs Redis for this."

**Short selling in Trade Through History.**

> "Right now it's long-only: you can only sell what you own, enforced by pre-trade checks. Short selling
> means allowing a negative position, so I'd need a margin rule (say, cash must cover a multiple of the
> short's current value), a risk check on the worst case, a forced buy-back if margin runs out, and a
> buy-and-hold comparison that still makes sense. The ledger already supports negative positions, since
> Market Maker allows shorts within position limits."

**Email confirmation and password reset.**

> "There's no email sending yet, so sign-up can reveal that an email is taken, and nobody can reset a
> password. I'd add an email provider, Identity's token providers for confirmation and reset, and change
> sign-up to always say 'check your inbox': the owner of an existing account gets a 'you already have an
> account' email instead. That closes the enumeration gap the README admits to."

Others from the roadmap you can mention: computer market makers and a round timer for Market Maker, and
a post-game coach explaining adverse selection, inventory risk and spread capture.

---

## Part 7: Mock interview script

Do this with a friend playing the interviewer. Give them this section; you only see the questions as
they're asked. About 35 minutes.

**1. Warm-up (3 minutes)**

- Interviewer: "Tell me about yourself and a project you're proud of."
- You: 20 seconds about you, then the **30-second pitch**.

**2. Project deep dive (10 minutes)**

- "Draw the architecture." (Draw five boxes: Engine, Game, Contracts, Api, Web; arrows for REST,
  SignalR and the database. Mention one origin, one container.)
- "How does an order flow from a click to a trade on someone else's screen?" (Button → API client →
  `POST /api/rooms/{code}/orders` with the trader key header → endpoint → room actor's mailbox →
  pre-trade risk → order book matches → ledger applies trades → endpoint pushes `bookUpdated` and
  `tradesExecuted` to the room's SignalR group → other browsers' handlers update and re-render.)
- "What happens if two players hit the same order at once?" (Both requests are queued in the room's
  mailbox; the worker runs them one at a time; the first fills, the second sees what's left.)
- Pick one at random: questions 2, 9, 21 or 23 from Part 5.

**3. Behavioural (8 minutes)**

- "Tell me about a time something failed in production or deployment." → Story 1.
- "Tell me about a design decision with a trade-off." → Story 3 or 5.
- "Tell me about a mistake you made." → Story 2 (the bug was yours; the test was how you owned it).

**4. Technical exercise (10 minutes)**

- "Implement a minimal order book with `AddLimit(side, price, qty)` that returns trades, using
  price-time priority." Talk while you code: two sorted maps, FIFO queue per level, match while the
  best opposite price crosses, trade at the resting price, rest the remainder. Then state complexity,
  then list tests you'd write (they're the names in `OrderBookTests.cs`). This is a LeetCode-style
  design question, so your daily practice applies: clarify, give a simple version, then optimise.

**5. Your questions (3 minutes)**

Always have two ready, for example:

- "What does a new graduate's first three months look like on this team?"
- "How do you test and deploy changes here, and how long from merge to production?"
- (Trading firms) "How do you measure and monitor latency in your systems?"

**Self-scoring after each run** (1 to 5 each):

| Area | What a 5 looks like |
|---|---|
| Clarity | Plain words first, then detail; no rambling |
| Accuracy | Every number and claim matches the repo |
| Depth | Can answer two levels of "why?" |
| Trade-offs | Names what was given up and when you'd choose differently |
| Ownership | "I decided", "I found", "I'd change", not "it just works" |
| Brevity | Most answers under 90 seconds |

---

## Check yourself

1. Where does the "4 million orders a second" figure come from, and what exactly was measured?
2. What are the four parts of a STAR answer, and which should be longest?
3. Give the one-sentence reason Tradeground runs only one replica.
4. Name three things the repo does *not* measure that you shouldn't claim.
5. What's the honest gap in account security, and how would you close it?

<details><summary>Answers</summary>

1. BenchmarkDotNet results recorded in the README: 100,000 realistic orders (limit and market, 16
   traders, crossing prices) matched in about 24 ms on one laptop core, so roughly 4 million a second.
   It's engine throughput, not end-to-end server latency.
2. Situation, Task, Action, Result. Action is the longest, and it's about what *you* did.
3. Rooms and order books live in one server's memory, so a second replica would split rooms and SignalR
   groups.
4. Any of: latency percentiles, user numbers, cold-start time after tuning, coverage percentage.
5. With no email sending, sign-up reveals that an email is already registered (rate limiting only slows
   it down). Email confirmation would let sign-up always say "check your inbox" and notify the existing
   owner instead.

</details>

---

## Interview questions about this lesson itself

Practise answering these meta-questions too, because they come up:

**Q1. "Did you build this alone? How did you learn it?"**

> Answer honestly about what you built, what you looked up, and how you learned it. Then prove depth
> by offering to walk through any file. Ownership means you can explain every line and every trade-off.

**Q2. "What are you most proud of?"**

> Pick one thing and go deep: the engine's correctness, proven by property and model-based tests, or
> the passwordless deployment. Depth beats breadth.

**Q3. "What would you do differently if you started again?"**

> Good honest answers: persist room events from the start so scaling out and auditing are easier; add
> load and accessibility tests earlier; set up email from day one to avoid the enumeration gap.

---

## Words to know

| Word | Meaning |
|---|---|
| **Elevator pitch** | A short, clear description of your project, in 30 seconds or 2 minutes. |
| **STAR** | Situation, Task, Action, Result: a structure for behavioural answers. |
| **Behavioural question** | "Tell me about a time when..." |
| **Throughput vs latency** | How many per second vs how long each one takes. |
| **Tail latency (p99)** | The slowest 1% of requests; what trading firms care about. |
| **Adverse selection** | Trading against someone better informed. |
| **Inventory risk** | Losing money on a position you're holding when the price moves. |
| **Backplane** | A shared channel (Redis, Azure SignalR Service) so several servers can reach every client. |
| **Event sourcing / append-only log** | Storing every change as an event you can replay. |
| **Margin** | Collateral required to hold a risky position like a short. |
| **Mutation testing** | Changing code slightly to check the tests notice. |
| **Load testing** | Measuring a system under many simultaneous users (k6, NBomber). |
