# Architecture

How Tradeground fits together, from the projects in the solution down to a single candle in a running
game. Every name in these diagrams (projects, classes, methods, events, tables, CI jobs) is taken from
the code, so you can search for it.

- [1. Project dependencies](#1-project-dependencies)
- [2. A request, from the browser to the engine](#2-a-request-from-the-browser-to-the-engine)
- [3. Placing an order in Market Maker](#3-placing-an-order-in-market-maker)
- [4. One Trade Through History tick](#4-one-trade-through-history-tick)
- [5. Data model](#5-data-model)
- [6. Deployment pipeline](#6-deployment-pipeline)

## 1. Project dependencies

```mermaid
flowchart BT
    Engine["Tradeground.Engine<br/>order book, matching"]
    Game["Tradeground.Game<br/>rooms, ledger, bots, market data"]
    Contracts["Tradeground.Contracts<br/>request/response DTOs, event names"]
    Web["Tradeground.Web<br/>Blazor WebAssembly"]
    Api["Tradeground.Api<br/>minimal APIs, SignalR, EF Core"]

    Game --> Engine
    Contracts --> Engine
    Web --> Contracts
    Api --> Game
    Api --> Contracts
    Api --> Web

    subgraph tests [Tests and tools]
        EngineTests[Tradeground.Engine.Tests]
        GameTests[Tradeground.Game.Tests]
        WebTests[Tradeground.Web.Tests]
        ApiTests[Tradeground.Api.Tests]
        E2E[Tradeground.E2E]
        Bench[Tradeground.Benchmarks]
        ChartData[Tradeground.ChartData]
    end

    EngineTests --> Engine
    Bench --> Engine
    GameTests --> Game
    ChartData --> Game
    WebTests --> Web
    ApiTests --> Api
    E2E --> Api
```

Arrows point from a project to the project it references (`<ProjectReference>` in each `.csproj`).

- **The engine knows nothing.** `Tradeground.Engine` has no references at all: no I/O, no clock, no
  framework. That is what makes it fast and easy to test.
- **The browser never sees the game rules.** `Tradeground.Web` references only `Tradeground.Contracts`
  (which brings in the engine's public types such as `BookSnapshot`), never `Tradeground.Game`. The
  hidden dice and future candles live in `Tradeground.Game`, so they cannot end up in the WebAssembly
  download. A test checks this.
- **The API references the web app** only so it can serve the compiled Blazor files
  (`UseBlazorFrameworkFiles`): one origin, one container.
- `Tradeground.ChartData` is the console tool that rebuilds the embedded chart data from Binance
  files; `Tradeground.Benchmarks` is the BenchmarkDotNet project the nightly workflow runs.

## 2. A request, from the browser to the engine

```mermaid
flowchart TD
    Browser["Browser<br/>Tradeground.Web (Blazor WebAssembly)"]
    Ingress["Azure Container Apps ingress<br/>HTTPS, adds X-Forwarded-For / -Proto<br/>transport: auto (WebSockets)"]
    Browser -- "HTTPS: REST + SignalR /hubs/market" --> Ingress
    Ingress -- "HTTP :8080" --> K

    subgraph K ["Kestrel: middleware in Program.cs order"]
        direction TB
        M1["1. UseExceptionHandler<br/>2. UseStatusCodePages"]
        M2["3. RoomBusyException catcher<br/>full mailbox becomes 503 + Retry-After: 1"]
        M3["4. UseSecurity<br/>UseForwardedHeaders, UseHsts, CSP and security headers"]
        M4["5. UseBlazorFrameworkFiles + UseStaticFiles<br/>(the app's files end here)"]
        M5["6. UseAccountsAsync<br/>UseAuthentication + UseAuthorization, only when accounts are on"]
        M6["7. UseRateLimits<br/>new-game, trading, global /api, password-attempts"]
        M1 --> M2 --> M3 --> M4 --> M5 --> M6
    end

    M6 --> Health["/health"]
    M6 --> Hub["MarketHub<br/>Subscribe, SubscribeHistory"]
    M6 --> Rest["MapRoomEndpoints, MapChartEndpoints,<br/>MapHistoryEndpoints, MapAccountEndpoints"]
    M6 --> Fallback["/api/** fallback: 404<br/>anything else: index.html"]

    Rest --> Registry["RoomRegistry / HistoryRoomRegistry<br/>code to actor"]
    Hub --> Registry
    Registry --> Actor["RoomActor / HistoryRoomActor<br/>bounded Channel, 1,000 items, one worker"]
    Ticker["HistoryTicker<br/>TimeProvider clock"] --> Actor
    Actor --> Room["GameRoom / HistoryRoom<br/>risk checks, Ledger, bots"]
    Room --> Book["OrderBook<br/>price-time matching"]
    Rest --> Records["IGameRecords<br/>EfGameRecords or NoGameRecords"]
    Records --> Db[("Azure Database for PostgreSQL")]
```

A request goes through the middleware in the order `Program.cs` adds it:

1. **Errors first.** `UseExceptionHandler` and `UseStatusCodePages` wrap everything, so any failure
   becomes a ProblemDetails response and never a stack trace.
2. **Backpressure.** A small inline middleware catches `RoomBusyException` (a room's mailbox is full)
   and answers 503 with `Retry-After: 1`.
3. **Security.** `UseSecurity` runs `UseForwardedHeaders` (the real client address and HTTPS scheme
   behind Azure's proxy, trusting only the last `X-Forwarded-For` entry), then HSTS, then the strict
   Content-Security-Policy and the other headers.
4. **Static files.** The Blazor app, its runtime and the fonts are served here and never reach the
   rate limiter or an endpoint.
5. **Accounts.** When `ConnectionStrings:Tradeground` is set, `UseAccountsAsync` applies migrations
   once at startup, then adds authentication (the `__Host-` cookie) and authorization.
6. **Rate limits.** `UseRateLimiter`, after static files and sign-in, with token buckets per client
   address. Two limits live outside it because the middleware can't see them: an endpoint filter on the
   room groups that counts lookups of codes matching no room (`CodeGuessLimiter`), and a hub filter that
   caps live connections and hub calls (`HubLimits`).
7. **Endpoints.** `/health`, the SignalR hub at `/hubs/market`, the four groups of minimal API
   endpoints, then the fallbacks.

Every game request then goes through a registry to the room's actor. The actor is the only thing that
touches a `GameRoom` or `HistoryRoom`, so the game code and the `OrderBook` have no locks.

## 3. Placing an order in Market Maker

Orders travel over REST; SignalR carries the result back to everyone in the room. The hub's only job is
to put a connection in the room's group and hand back a starting snapshot.

```mermaid
sequenceDiagram
    autonumber
    actor P as Player (Room.razor)
    actor O as Other players
    participant Hub as MarketHub
    participant EP as RoomEndpoints.PlaceOrder
    participant Reg as RoomRegistry
    participant A as RoomActor (mailbox + worker)
    participant R as GameRoom
    participant B as OrderBook
    participant L as Ledger

    Note over P,Hub: On page load: subscribe before fetching state, so no event falls in the gap
    P->>Hub: Subscribe(code) over WebSocket
    Hub->>Reg: TryGet(code)
    Hub->>Hub: Groups.AddToGroupAsync(connectionId, "room:CODE")
    Hub->>A: Ask(r => r.Snapshot())
    A-->>Hub: BookSnapshot
    Hub-->>P: BookSnapshot

    Note over P,EP: Rate limiter "trading" policy checked first (429 if over)
    P->>EP: POST /api/rooms/{code}/orders + X-Trader-Key
    EP->>EP: Enum.IsDefined(Side, Type) else 400
    EP->>Reg: TryGet(code) else 404
    EP->>A: Ask(r => IsPlayer ? (Submit(order), Snapshot()) : null)
    alt mailbox full (1,000 items)
        A-->>EP: RoomBusyException
        EP-->>P: 503 Retry-After: 1
    else queued
        A->>R: Submit(order) on the single worker
        R->>R: CheckOrder, then CheckRisk (position limits)
        R->>B: Submit(request)
        B-->>R: OrderResult (fills at resting prices)
        loop each trade
            R->>L: Apply(trade)
        end
        R-->>A: OrderResult + BookSnapshot (same work item)
        A-->>EP: outcome
    end
    alt not accepted
        EP-->>P: 200, Status = Rejected
    else accepted
        EP->>Hub: Clients.Group("room:CODE").SendAsync("bookUpdated", snapshot)
        Hub-->>P: bookUpdated
        Hub-->>O: bookUpdated
        opt trades happened
            EP->>Hub: SendAsync("tradesExecuted", public trades)
            Hub-->>O: tradesExecuted
        end
        EP-->>P: 200 PlaceOrderResponse
    end
```

- **One work item, one consistent answer.** The player check, the match and the snapshot run inside a
  single `Ask`, so the snapshot broadcast is exactly the book right after this order.
- **A rejected order is 200, not 400.** A risk rejection is a normal business result, like an
  exchange's reject message; 400 is for malformed requests.
- **The endpoint broadcasts, not the actor.** `IHubContext<MarketHub>` sends after the worker is done,
  so slow network writes never hold up the room's queue.
- Settlement, news (`clueRevealed`) and new players (`playerJoined`) follow the same pattern.

## 4. One Trade Through History tick

```mermaid
sequenceDiagram
    autonumber
    participant T as HistoryTicker.RunAsync
    participant Clock as TimeProvider
    participant A as HistoryRoomActor
    participant H as HistoryRoom
    participant B as OrderBook
    participant Bots as ComputerTrader (x4)
    participant G as Group "history:CODE"
    participant Rec as IGameRecords

    loop n = 1 .. PlayCandles
        T->>Clock: Task.Delay(started + Interval * n - now)
        T->>A: AskWithRetry(r => r.Advance() ...)
        Note right of T: RoomBusyException: wait 50 ms and retry, the clock never gives up
        A->>H: Advance() on the room's worker
        H->>H: Played++, next candle
        H->>B: QuoteHouse(): cancel the house's orders,<br/>re-quote 10 levels around the close
        H->>B: TriggerStops(close): stop-losses become market sells
        loop each bot
            H->>Bots: Decide(closes, holding)
            Bots-->>H: BuyAll / SellAll / hold
            H->>B: Submit(market order)
        end
        opt last candle
            H->>H: Finish(): cancel open orders, rank by value
            A->>A: MarkFinished(now)
        end
        H-->>T: Tick(candle event, trades, final view, records)
        T->>G: SendAsync("historyCandle", HistoryCandleEvent incl. BookSnapshot)
        opt trades this candle
            T->>G: SendAsync("historyTrades", trades)
        end
        opt finished
            T->>G: SendAsync("historyFinished", HistoryRoomView with the reveal)
            T-)Rec: SaveResultsAsync: RecordHistoryResultAsync per signed-in player
        end
    end
```

- **The clock is injected.** `HistoryTicker` waits on `TimeProvider`, so tests swap in a fake clock and
  play a six-minute game instantly.
- **No drift.** Candle *n* is due at `started + Interval * n`, worked out from the start each time, so a
  slow tick does not push the whole game past its time limit.
- **Order inside a tick is fixed:** the house re-quotes first (which can fill resting player orders),
  then stops fire, then the four computer traders (Holly Holder, Trend Tom, Panic Pete, Dip Dana) act.
- **Saving never blocks the game.** Results are written after the final broadcast, off the room's worker,
  and a database failure is logged and ignored.

## 5. Data model

Only used when accounts are on. EF Core with the snake_case naming convention; the schema comes from the
`CreateAccounts` migration (`src/Tradeground.Api/Data/Migrations`). Game state is never stored here:
rooms live in memory, and only finished results are saved.

```mermaid
erDiagram
    users ||--o{ chart_calls : "makes (cascade delete)"
    users ||--o{ history_results : "finishes (cascade delete)"
    users ||--o{ user_claims : has
    users ||--o{ user_logins : has
    users ||--o{ user_tokens : has
    users ||--o{ user_roles : has
    roles ||--o{ user_roles : has
    roles ||--o{ role_claims : has

    users {
        text id PK
        varchar user_name
        varchar normalized_user_name UK
        varchar email
        varchar normalized_email "indexed"
        bool email_confirmed
        text password_hash
        text security_stamp
        text concurrency_stamp
        text phone_number
        bool phone_number_confirmed
        bool two_factor_enabled
        timestamptz lockout_end
        bool lockout_enabled
        int access_failed_count
        varchar display_name "3 to 20 chars, public"
        varchar normalized_display_name UK
        timestamptz created_at
    }

    chart_calls {
        bigint id PK
        text user_id FK
        varchar symbol "max 20"
        timestamptz moment_now
        varchar timeframe "max 8"
        varchar call "Up or Down"
        bool correct "null when flat"
        timestamptz at
    }

    history_results {
        bigint id PK
        text user_id FK
        varchar scenario_id "max 64"
        varchar scenario_title "max 200"
        varchar mode "max 32"
        int minutes
        bigint starting_cash "cents"
        bigint final_value "cents"
        bigint buy_and_hold_value "cents"
        int rank
        int players
        timestamptz finished_at
    }

    roles {
        text id PK
        varchar name
        varchar normalized_name UK
        text concurrency_stamp
    }

    user_roles {
        text user_id PK, FK
        text role_id PK, FK
    }

    user_claims {
        int id PK
        text user_id FK
        text claim_type
        text claim_value
    }

    role_claims {
        int id PK
        text role_id FK
        text claim_type
        text claim_value
    }

    user_logins {
        text login_provider PK
        text provider_key PK
        text provider_display_name
        text user_id FK
    }

    user_tokens {
        text user_id PK, FK
        text login_provider PK
        text name PK
        text value
    }

    data_protection_keys {
        int id PK
        text friendly_name
        text xml
    }
```

- **Two tables of our own.** `chart_calls` (one row per Up or Down call) and `history_results` (one row
  per finished Trade Through History game), both owned by a user with `ON DELETE CASCADE`, so deleting
  an account removes every saved game in the database itself.
- **Indexes match the queries.** `chart_calls (user_id, at)` serves the dashboard's time-ordered stats;
  `history_results (user_id, finished_at)` serves "your games, newest first";
  `history_results (scenario_id, user_id)` serves a per-scenario leaderboard.
- **Display names are unique regardless of case**, enforced by the unique index on
  `normalized_display_name`, not just by the validator.
- **Identity's tables are renamed** (`AspNetUsers` to `users` and so on) so every table reads the same.
  Roles exist because Identity creates them; Tradeground does not use them yet.
- **`data_protection_keys`** holds the keys that encrypt the sign-in cookie, so players stay signed in
  when the app scales to zero or a new version is deployed.
- **Money is integer cents** (`bigint`), as everywhere else in the code.

## 6. Deployment pipeline

```mermaid
flowchart LR
    subgraph GH ["GitHub Actions: .github/workflows/ci.yml"]
        direction LR
        Test["test<br/>restore, build (warnings are errors),<br/>unit, property, integration and<br/>Testcontainers tests (Category != E2E)"]
        E2E["e2e<br/>Playwright + Chromium<br/>plays every game"]
        Docker["docker<br/>build src/Tradeground.Api/Dockerfile<br/>push only on main"]
        Deploy["deploy<br/>main only, environment: production"]
        Test --> E2E
        Test --> Docker
        E2E --> Deploy
        Docker --> Deploy
    end

    Docker -- "ghcr.io/goldengamer255/tradeground:commit-sha" --> GHCR[("GitHub Container Registry<br/>public package")]

    subgraph Azure ["Azure: resource group, New Zealand North"]
        direction TB
        Entra["Microsoft Entra ID<br/>federated credential<br/>(infra/github-access.bicep, one-time)"]
        ARM["az deployment group create<br/>infra/main.bicep, image tag = commit sha"]
        App["Container App 'tradeground'<br/>0.25 vCPU, 0.5 GiB<br/>minReplicas 0, maxReplicas 1"]
        Pg[("PostgreSQL Flexible Server 17<br/>Standard_B1ms, 32 GB<br/>infra/database.bicep")]
        MI["Managed identity tradeground-app"]
        ARM --> App
        ARM --> Pg
        App -. "runs as" .-> MI
        MI -- "Entra token, no password" --> Pg
    end

    Deploy -- "OIDC token (id-token: write)" --> Entra
    Deploy --> ARM
    GHCR -- "image pull" --> App
    Deploy -- "curl /health, 6 tries" --> App

    Nightly["nightly.yml<br/>BenchmarkDotNet, 06:00 UTC"] -.-> Bench[("benchmark-results artifact")]
```

- **Pull requests only check.** `test`, `e2e` and `docker` (build without pushing) run on every pull
  request; a newer push cancels the older run.
- **A push to main is a release.** `docker` pushes an image tagged with the commit SHA, so every deploy
  is exactly one version of the code and rolling back means deploying an older tag.
- **`deploy` needs both `docker` and `e2e`.** It checks the image is public (Azure pulls it without a
  password), signs in to Azure with OpenID Connect (`azure/login` with `vars.AZURE_CLIENT_ID`, no stored
  secret), applies `infra/main.bicep` with the new image, and waits for `/health` to answer.
- **No passwords at runtime either.** The app runs as the user-assigned managed identity
  `tradeground-app` and signs in to PostgreSQL with a short-lived Entra token.
- **One replica on purpose.** `maxReplicas: 1` because rooms live in memory; see
  [interview/system-design.md](interview/system-design.md) for what changes when that is no longer enough.
