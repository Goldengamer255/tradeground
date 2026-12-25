# How would you scale Tradeground?

A walk-through you could give in an interview, in plain English. The numbers marked "rough" are
estimates to reason with, not measurements; the engine benchmark is measured (see the README).

## 1. Start with what exists today

- **One container, one replica.** Azure Container Apps, 0.25 vCPU and 0.5 GiB, `minReplicas: 0`,
  `maxReplicas: 1` (`infra/main.bicep`).
- **Rooms live in memory.** `RoomRegistry` and `HistoryRoomRegistry` map a six-letter code to an actor;
  `ChartRunStore` holds Up or Down runs. Caps: 500 Market Maker rooms, 500 history rooms, 10,000 chart
  runs, 100 players per room.
- **Actor per room.** Each room has a bounded `Channel` mailbox (1,000 items) and one worker, so the
  game code needs no locks. A full mailbox answers 503 with `Retry-After: 1`.
- **SignalR on the same server.** Clients join groups (`room:CODE`, `history:CODE`) on `/hubs/market`
  and the server pushes book updates, trades and candles.
- **PostgreSQL** (Burstable B1ms) holds accounts and finished results only. Leaderboards are queried live.
- **Rate limits are in process**: token buckets per client address, in this one server's memory.

The key fact: the matching engine does **100,000 orders in 24 ms** on one core, about 4 million orders
a second, or roughly 0.25 microseconds per order. Even on a quarter of a core that is around a million
orders a second. **The engine is not what breaks.** HTTP handling, JSON and SignalR fan-out are.

## 2. Back-of-envelope load (rough)

Assume an active Market Maker player sends one order every 3 seconds and rooms hold 30 players.

- One room: 10 orders/s. Each order sends `bookUpdated` (and often `tradesExecuted`) to 30 connections,
  so about **300 to 600 outgoing messages a second per room**.
- Engine time for those 10 orders: about 2.5 microseconds. Everything else is network and serialisation.
- Trade Through History is lighter: one candle every 1.2 to 5.5 seconds per room (65 to 100 candles over
  2, 4 or 6 minutes) to at most 8 players.

| Concurrent players | Orders/s | Pushes/s (rough) | What breaks first |
|---|---|---|---|
| ~100 (today: a few classes) | ~30 | ~1,000 | Nothing; the cold start from zero is the main annoyance |
| 1,000 (10x) | ~330 | ~10,000-20,000 | CPU on a 0.25 vCPU container; the 500-room cap |
| 10,000 (100x) | ~3,300 | ~100,000+ | One server is not enough; in-memory rooms block adding a second |
| 100,000 (1000x) | ~33,000 | ~1,000,000+ | Connections, fan-out, a single point of failure, the database |

## 3. 10x: scale up, not out

- **Bigger container** (1 to 2 vCPU, 2 to 4 GiB) and `minReplicas: 1` so nobody waits for a cold start.
  Cheapest and changes no code.
- **Measure before raising caps.** Use `dotnet-counters` and a memory snapshot to find the real memory
  per room and per connection, then raise `MaxRooms` with evidence.
- **Add observability now** (see section 6), so the next step is driven by data.

## 4. 100x: more than one server

A second replica today would split players: two players in the same room could land on different
servers, and only one has the room. Options, with trade-offs:

- **Sticky sessions** (Container Apps session affinity). Pins a *client* to a replica. Enough for Up or
  Down, whose state is per player, but not for rooms: two players are two clients and can be pinned to
  different replicas. Not a full answer.
- **Shard rooms by code.** Make the room code decide the replica (for example, a consistent hash of the
  code, or a shard prefix in the code), and route `/api/rooms/{code}/...` and hub connections there
  with a small gateway such as YARP. Every member of a room then talks to the server that owns it, and
  SignalR groups stay local. Trade-off: a gateway to run, and rebalancing when replicas change.
- **Azure SignalR Service** (or a Redis backplane, already on the roadmap). Takes the WebSocket
  connections off our servers (a Standard unit holds about 1,000 connections) and lets any replica send
  to any group. Trade-off: cost per unit and per message, and it fixes fan-out, not room ownership: the
  hub's `Subscribe` still calls `room.Ask`, so it must still reach the owning replica.
- **Things that quietly assume one replica** and must change: migrations run at startup in
  `UseAccountsAsync` (move to a `dotnet ef migrations bundle` step in the pipeline), and rate limits
  are per process (N replicas means N times the limit). The sign-in cookie keys are already in the
  database, so cookies keep working across replicas.

## 5. 1000x: room state out of process

- **Distributed actors.** The code is already one actor per room, so Microsoft Orleans (virtual actors,
  "grains") is a natural fit: the runtime places each room on a silo, routes calls to it and moves it
  when a node dies. Akka.NET cluster sharding is the alternative.
- **Keep the book in memory, persist the events.** Storing the book in Redis would add a network round
  trip (around half a millisecond) to a 0.25 microsecond match, thousands of times slower. Better: the
  owning node keeps the book in memory and appends each accepted order to a durable log; after a crash,
  replay the log. The engine is deterministic, so a replay rebuilds the same book.
- **Database reads.** Cache leaderboards for 30 to 60 seconds (output caching or Redis): they are the
  same for everyone and nobody minds a minute of delay. Add a read replica for dashboards and
  leaderboards (that means leaving the Burstable tier), or a materialised view refreshed on a schedule.
  Writes are one small row per call or game, so batch them if needed.
- **Rate limits at the edge.** Azure Front Door with WAF rate-limit rules (or API Management) stops a
  flood before it costs a container anything, and limits become global instead of per replica. Keep the
  in-app limits for per-game rules.

## 6. Observability with OpenTelemetry

- **Traces** for ASP.NET Core, SignalR and Npgsql, so one slow order can be followed end to end.
- **Metrics that matter here:** mailbox depth per room, 503 and 429 counts, rooms open, SignalR
  connections, late ticks (candle sent after its due time), and p95 order latency.
- **Export** over OTLP to Azure Monitor. Trade-off: the project deliberately has no paid log storage
  today, so sample traces and keep metrics cheap.

## 7. How to say it in one minute

"Today it is one small container with rooms in memory and an actor per room, which keeps the game code
lock-free. The engine does 4 million orders a second, so it is never the bottleneck: SignalR fan-out is.
At 10x I would scale up and add metrics. At 100x I would run several replicas, route every room to the
replica that owns it by its code, and move connections to Azure SignalR Service, fixing the things that
assume one server: migrations at startup and per-process rate limits. At 1000x I would move to
distributed actors like Orleans with an event log for recovery, cache leaderboards and add read
replicas, and rate-limit at the edge. At each step I would measure first, because the right fix depends
on what actually breaks."
