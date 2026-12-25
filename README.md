# Tradeground

**A playground for learning to trade.** Real market history, pretend money, and three games that go
from your first price chart to how professional trading firms think. Free, in the browser; accounts are
optional.

**Live:** https://tradeground.ashyriver-892f9924.newzealandnorth.azurecontainerapps.io
(it sleeps when nobody is playing, so the first visit can take a few seconds to wake it)

![Tradeground home page](docs/screenshots/home.png)

| Game | Level | Teaches | Players |
|---|---|---|---|
| **Up or Down** | Easy | Reading price charts across timeframes | Solo |
| **Trade Through History** | Medium | Buying, selling, stop-losses and slippage through a real order book | Solo, vs computer traders, or friends |
| **Market Maker** | Advanced | How trading firms make money: quoting, information and risk | 2+ (host + players) |

Sign in (optional) and every call and game is saved to a **dashboard**: streaks, accuracy by timeframe
and over time, previous games against buy-and-hold, and leaderboards.

**Built with** C# and .NET 10 end to end: ASP.NET Core minimal APIs and SignalR, Blazor WebAssembly in the
browser, EF Core with PostgreSQL and ASP.NET Core Identity, xUnit, FsCheck, Testcontainers and Playwright,
Docker, GitHub Actions, and Azure Container Apps with infrastructure as code (Bicep).

## The games

### Up or Down

![Up or Down after a call](docs/screenshots/up-or-down-after.png)

One real crypto chart, stopped at "now". The timeframe tabs (1m, 15m, 30m, 1h, 4h) zoom in and out on
that **same** chart, like a real charting app. Call **Up** or **Down** on the timeframe you're viewing; the
call is decided 20 candles ahead on that timeframe (20 minutes on 1m, 3 days and 8 hours on 4h). Then the
future replays, the market and dates are revealed, and you can flip timeframes to see what happened at every
zoom level.

- **Real data.** 120 chart moments: BTC, ETH, BNB and XRP against USDT on ten different months from 2019 to
  2026 (calm markets, the 2020 crash, the 2021 and 2022 crashes, rallies), from
  [Binance public data](https://data.binance.vision). [`tools/Tradeground.ChartData`](tools/Tradeground.ChartData)
  rebuilds the file.
- **Every timeframe lines up.** Startup validation (and a test) checks every frame is complete, evenly spaced,
  starts its future exactly at "now" and agrees on the price at "now".
- **Nothing to peek at.** The server holds the future candles until the call. Prices are an index where "now"
  is 100 and candles carry no timestamps, so neither the price nor the dates give the market away.

### Trade Through History

![The end of a Trade Through History game](docs/screenshots/history-finish.png)

A real market from the past plays out one candle at a time. You don't know which market or which year.
Buy and sell through a live order book, set stop-losses, and race the clock (2, 4 or 6 minutes) with
10,000, 100,000 or 1,000,000 pretend credits. At the end the market, dates and story are revealed, and you
find out whether you beat simply buying and holding.

- **Ten real episodes:** the 2020 COVID crash, Bitcoin's late-2020 rally, the May 2021 crash, the 2022
  collapse, FTX, a quiet 2023 summer, XRP's 2024 rally (daily crypto candles), and EUR/USD around 2008,
  GBP/USD around the Brexit vote and USD/JPY in 2022 (weekly Federal Reserve rates).
- **A real order book, not a price feed.** A house market maker quotes a ladder of prices around the
  historical price, so big orders pay more for the later units (slippage), limit orders wait on the book,
  and a stop-loss turns into a market sell that can fill below its trigger in a crash.
- **Solo, against computer traders, or with friends.** Holly Holder buys and holds, Trend Tom follows a
  moving average, Panic Pete buys rises and sells drops, Dip Dana buys dips. Friends join with a room code.
- **Long-only and honest.** Pre-trade checks stop you spending cash or selling units you've already
  committed to other orders.

### Market Maker

![A Market Maker room](docs/screenshots/market-maker-room.png)

Picture an airport currency booth: it buys dollars a little cheaper than it sells them, and earns the gap.
In Market Maker, the players are the booths. Every round has a **hidden value**: in *Ten Dice*, the contract
settles at the sum of ten hidden dice, each player privately sees one, and the host reveals more as "news".
Players trade with each other on a live limit order book; at the end every position closes at the true value
and players are ranked by profit and loss. *Lemonade Stand* is the same game in friendlier words for
younger players.

## Accounts and the dashboard

Guests can play everything. An account (email and password) saves every Up or Down call and every Trade
Through History result to PostgreSQL, and the dashboard turns them into streaks, an activity calendar,
accuracy by timeframe and over time (next to the 50% coin-flip line), and previous games against
buy-and-hold. Leaderboards rank accuracy (with a minimum number of calls, since streaks are mostly luck) and
best returns.

![The player dashboard](docs/screenshots/dashboard.png)

- **Optional by design.** Without a database configured, the app runs exactly as before and account pages
  say accounts are off. Games report results through an `IGameRecords` interface, so they never depend on
  the database.
- **Security.** ASP.NET Core Identity with a `__Host-` cookie (HttpOnly, Secure, SameSite=Strict as the CSRF
  defence), 10-character minimum passwords without composition rules (NIST style), lockout after 5 wrong
  tries, per-IP rate limits on password endpoints, one identical message for "unknown email", "wrong
  password" and "locked" (with a decoy hash check so timing doesn't leak which), and deleting an account
  needs the password and removes every saved game.
- **No email yet.** There's no email sending, so no confirmation or password-reset emails; sign-up can
  reveal that an email is taken, which the rate limit slows down.

## Architecture

```mermaid
flowchart LR
    subgraph Browser[Browser: Tradeground.Web, Blazor WebAssembly, C#]
        Pages[Pages and components]
    end
    Pages -- REST + cookie --> API
    Pages <-- SignalR push --> Hub
    Contracts[[Tradeground.Contracts<br/>shared request and response shapes]] -.- Pages
    Contracts -.- API
    subgraph Tradeground.Api
        API[Minimal API endpoints] --> Actor[Actor per room<br/>one mailbox + worker]
        Hub[MarketHub] --> Actor
        Ticker[History ticker<br/>TimeProvider] --> Actor
        API --> Records[IGameRecords]
        Records --> Db[(PostgreSQL<br/>EF Core + Identity)]
    end
    Actor --> Rooms
    subgraph Tradeground.Game
        Rooms[GameRoom / HistoryRoom<br/>risk checks, bots, settlement] --> Ledger[Ledger<br/>double-entry]
    end
    Rooms --> Book
    subgraph Tradeground.Engine
        Book[OrderBook<br/>price-time matching]
    end
```

| Project | Responsibility |
|---|---|
| `Tradeground.Engine` | Limit order book and matching engine. Pure C#, no I/O, deterministic. |
| `Tradeground.Game` | Game rules: hidden values, the history replay, the house market maker and computer traders, ledger, risk checks, settlement, and the embedded market data. |
| `Tradeground.Contracts` | The request and response shapes the API and the browser share, with a source-generated JSON context. |
| `Tradeground.Web` | The browser app: Blazor WebAssembly in C#. Never references `Tradeground.Game`, so future candles and hidden dice can't be in the download (a test enforces it). |
| `Tradeground.Api` | Minimal API, SignalR hub, one actor per room, the history ticker, accounts (Identity + EF Core + PostgreSQL). Also hosts the browser app: one origin, one container. |

### Key design decisions

- **Integer money.** Prices, cash and quantities are integers end to end; no floating point where money is involved.
- **Price-time priority.** Best price first; at the same price, earliest order first. Trades execute at the resting order's price.
- **Single-threaded book, actor per room.** Requests queue into a bounded `Channel`; one worker owns each room. No locks, strict ordering, backpressure (HTTP 503 when a mailbox is full).
- **Time is injected.** The Trade Through History ticker runs on `TimeProvider`, so tests (and the browser tests) play a timed game to the end instantly with a fake clock. Candle *n* is due at start + *n* × interval, so a slow server can't stretch a game past its limit.
- **Double-entry ledger.** Cash and units only move between accounts, including the house's, so totals never change; property tests check it on random games.
- **Pre-trade risk.** Orders are rejected before reaching the book if the worst case breaks a limit (position limits in Market Maker; cash and owned units in Trade Through History).
- **Self-trade prevention.** An order never matches the same trader's resting order.
- **Deterministic.** A seeded SplitMix64 generator makes every Market Maker round reproducible. Only tests and local development may choose the seed; on the live site the server picks it, so nobody can know the dice in advance.
- **Limits against abuse.** Per-client rate limits (ASP.NET Core's rate limiter, keyed on the real address behind Azure's proxy, IPv6 by /64 block) on starting games, trading and the API as a whole, sized so a class of 30 behind one school address never notices; 429 with `Retry-After` and a plain-English reason. Room caps per server and per client, idle and finished rooms cleared away, order size and price limits checked before any arithmetic, and a 1 MB request cap.
- **Privacy by design.** Guests get random 128-bit seat keys and generated names; accounts store an email, a display name and game results, nothing else.

### Web app

The browser app is **C# all the way down**: Blazor WebAssembly components call the API with typed HTTP
requests and listen for live updates with the C# SignalR client. A small JavaScript file covers what C#
can't reach on its own (storage, the native dialog, keyboard shortcuts, the clipboard, and Web Animations).

- **One set of types on both sides.** `Tradeground.Contracts` is used by the API and the browser alike, so the
  two can't disagree; the source-generated JSON context keeps serialisation working after trimming.
- **Live without losing input.** REST for actions, SignalR for pushes. Clients subscribe *before* fetching
  state so no event falls in the gap.
- **A strict security policy.** `default-src 'self'` plus `'wasm-unsafe-eval'` for WebAssembly. No inline
  scripts or styles, self-hosted fonts, no third parties. HSTS over HTTPS, a `Permissions-Policy` that
  switches off the camera, microphone, location and the like, and `Cross-Origin-Opener-Policy: same-origin`.
- **Designed system, purposeful motion.** Tokens, components and motion rules live in
  [`docs/DESIGN.md`](docs/DESIGN.md). Motion shows what changed (a candle printing, a book level flashing,
  a verdict stamping on) and switches off for `prefers-reduced-motion`. Blue/orange instead of green/red
  for colour-blind players, keyboard-operable, works at phone width.

## Running locally

Requirements: [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). Docker for the database,
the account tests and the container image.

```bash
dotnet test                                  # everything; account tests skip if Docker isn't running
dotnet run --project src/Tradeground.Api     # http://localhost:5080, guests only
```

With accounts, against a local PostgreSQL in Docker:

```bash
docker run -d --name tg-pg -e POSTGRES_USER=tradeground -e POSTGRES_PASSWORD=local_dev_only \
  -e POSTGRES_DB=tradeground -p 55432:5432 postgres:17-alpine
ConnectionStrings__Tradeground="Host=localhost;Port=55432;Database=tradeground;Username=tradeground;Password=local_dev_only" \
  dotnet run --project src/Tradeground.Api
```

Or the whole stack: `docker compose up --build`, then http://localhost:8080.

### API at a glance

| Method | Path | Who | Purpose |
|---|---|---|---|
| GET | `/api/charts/timeframes` | anyone | Up or Down timeframes |
| POST | `/api/charts` | anyone | Start a run; returns a chart key and the chart's history |
| GET | `/api/charts/mine?timeframe=1h` | chart player | The current chart at any timeframe |
| POST | `/api/charts/mine/call` | chart player | Call it; reveals the future on every timeframe (saved if signed in) |
| POST | `/api/charts/mine/next` | chart player | Deal a new chart |
| GET | `/api/history/options` | anyone | Time limits, starting money and the computer traders |
| POST | `/api/history/rooms` | anyone | Create a game (solo, vs computer traders or friends) |
| POST | `/api/history/rooms/{code}/players` | player | Join a friends game |
| POST | `/api/history/rooms/{code}/start` | host | Start a friends game |
| GET | `/api/history/rooms/{code}` | anyone | The game so far: played candles only, quotes, standings; the reveal once finished |
| GET | `/api/history/rooms/{code}/me` | player | Cash, units, value, open orders and stop-losses |
| POST, DELETE | `/api/history/rooms/{code}/orders[/{id}]` | player | Place or cancel an order |
| POST, DELETE | `/api/history/rooms/{code}/stops[/{id}]` | player | Add or cancel a stop-loss |
| GET | `/api/modes` | anyone | Market Maker modes |
| POST | `/api/rooms` | host | Create a Market Maker room; returns code and host key |
| POST | `/api/rooms/{code}/players` | player | Join; returns a seat key, name and private clue |
| GET | `/api/rooms/{code}`, `/book`, `/me` | anyone / player | Room state, order book, your account |
| POST, DELETE | `/api/rooms/{code}/orders[/{id}]` | player | Place or cancel an order |
| POST | `/api/rooms/{code}/clues`, `/settlement` | host | Reveal news; end the round |
| GET | `/api/account/status` | anyone | Whether accounts are switched on, and who is signed in |
| POST | `/api/account/register`, `/login`, `/logout` | anyone | Accounts (rate-limited) |
| GET | `/api/account/me`, `/dashboard` | signed in | Who you are; streaks, accuracy, activity and previous games |
| DELETE | `/api/account` | signed in | Delete the account and every saved game (needs the password) |
| GET | `/api/leaderboard/up-or-down`, `/history` | anyone | Leaderboards |

Seat keys travel in headers (`X-Trader-Key`, `X-Host-Key`, `X-Chart-Key`, `X-History-Key`,
`X-History-Host-Key`). Live updates: connect to `/hubs/market` and call `Subscribe(code)` (Market Maker:
`bookUpdated`, `tradesExecuted`, `clueRevealed`, `playerJoined`, `roundSettled`) or `SubscribeHistory(code)`
(`historyCandle`, `historyBook`, `historyTrades`, `historyRoom`, `historyFinished`).

## Testing

| Layer | Tooling | Runs |
|---|---|---|
| Unit tests (market and game rules as test names) | xUnit, Shouldly | Every push |
| Property-based tests: random order flow and random history games | FsCheck | Every push |
| Model-based test (optimised book vs. a simple model) | FsCheck | Every push |
| Integration tests (real app over HTTP and SignalR, fake clock for timed games) | WebApplicationFactory, FakeTimeProvider | Every push |
| Database tests (accounts, saved games, dashboard and leaderboard queries) on real PostgreSQL | Testcontainers | Every push |
| End-to-end tests: real browser plays every game, two players trade live, sign-up to dashboard | Playwright, Chromium | Every push, before deploy |
| Hosting and security (deep links, 404s, security headers, rate limits, no stack traces, no answers in the browser download) | WebApplicationFactory | Every push |
| Benchmarks (orders per second, allocations) | BenchmarkDotNet | Nightly |

Invariants checked on random sessions: the book is never crossed; every order is accounted for; trades
respect both prices; no self-trades; total cash and units are constant; nobody's cash or units go negative
in Trade Through History; settlement P&L sums to zero.

**Matching engine speed** (BenchmarkDotNet, .NET 10, one core of a laptop): 100,000 realistic orders
(limit and market, 16 traders, crossing prices) match in **24 ms**, about **4 million orders a second**;
10,000 in 1.7 ms. About 540 bytes allocated per order.

```bash
dotnet run -c Release --project benchmarks/Tradeground.Benchmarks
```

## Deployment

Tradeground runs on **Azure Container Apps** with **Azure Database for PostgreSQL** in New Zealand North,
described as code in [`infra/`](infra) (Bicep) and shipped by the pipeline that tests it:

```
push to main → build, unit/integration/database tests → browser tests → Docker image → ghcr.io (tagged with the commit)
             → az deployment group create (infra/main.bicep) → check /health on the live site
```

- **No passwords anywhere.** GitHub signs in to Azure with OpenID Connect: a short-lived token for this
  repo's `production` environment (only `main` may use it), trusted by a managed identity with rights to
  one resource group ([`infra/github-access.bicep`](infra/github-access.bicep)). The app signs in to
  PostgreSQL with its own managed identity and a short-lived Microsoft Entra token; password sign-in is
  switched off on the server.
- **One replica, scale to zero.** Rooms live in memory, so a second copy would split players across
  servers; at most one runs, and none when nobody is playing. A chiseled, precompiled (ReadyToRun) image
  keeps the wake-up short, and a loading screen covers it.
- **Costs nothing.** The smallest container size, Azure's free PostgreSQL allowance (B1ms, 32 GB), no paid
  log storage, and a public image on GitHub's free registry.

## Roadmap

- [x] Matching engine, game rules, REST + SignalR API, tests, CI, Docker
- [x] Front end in C# with Blazor WebAssembly, with a design system and motion
- [x] Azure Container Apps deployment with Bicep and a passwordless deploy pipeline
- [x] Trade Through History: solo, against computer traders, or with friends
- [x] Optional accounts (ASP.NET Core Identity, PostgreSQL via EF Core), dashboard and leaderboards
- [x] Playwright end-to-end tests, Testcontainers database tests
- [ ] Short selling and more episodes in Trade Through History
- [ ] Email confirmation and password reset
- [ ] Market-maker bots, round timer and automatic news in Market Maker
- [ ] Redis SignalR backplane so rooms can run on more than one server
- [ ] Post-game coach (adverse selection, inventory risk, spread capture)

## Data and third-party assets

- Crypto candles (Up or Down and Trade Through History): [Binance public market data](https://data.binance.vision),
  licensed [CC BY-NC-SA 4.0](https://creativecommons.org/licenses/by-nc-sa/4.0/). The derived files
  `src/Tradeground.Game/Charts/crypto-moments.json` and `src/Tradeground.Game/History/history-scenarios.json`
  are shared under the same license. Because of the non-commercial term, a paid version would need another source.
- Forex (Trade Through History): Board of Governors of the Federal Reserve System (US), H.10 Foreign Exchange
  Rates, retrieved from [FRED](https://fred.stlouisfed.org/), Federal Reserve Bank of St. Louis. Public domain.
- Fonts, self-hosted in `src/Tradeground.Web/wwwroot/fonts`: [Bricolage Grotesque](https://github.com/ateliertriay/bricolage)
  and [IBM Plex Sans](https://github.com/IBM/plex) (SIL Open Font License 1.1; license texts alongside the fonts).

## Disclaimer

Educational simulation. Not financial advice. No real money is involved.
