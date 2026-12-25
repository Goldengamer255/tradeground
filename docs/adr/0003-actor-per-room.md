# ADR-0003: One actor per room with a bounded mailbox, and 503 when it is full

## Status

Accepted. Introduced in the first commit (`ff0c5a2`), made generic for Trade Through History later.

## Context

ASP.NET Core handles requests on many threads at once. Several players in one room can place orders in
the same millisecond, and Trade Through History also has a background ticker revealing candles. The order
book (ADR-0002) and the game rooms (`GameRoom`, `HistoryRoom`) are not thread-safe, and every room must
process orders in one well-defined sequence so results are fair and reproducible.

## Decision

Each room is wrapped in an **actor**: `Actor<TRoom>` in `src/Tradeground.Api/Rooms/RoomActor.cs`.

- Requests never touch the room directly. They call `Ask(room => ...)`, which puts a work item into a
  `System.Threading.Channels` channel and returns a `Task` for the result.
- One background loop (`SingleReader = true`) takes items out one at a time and runs them. Only that loop
  ever touches the room, so the game code needs no locks.
- The channel is **bounded at 1,000 items**. `Ask` uses `TryWrite`, which fails immediately when the
  mailbox is full, and the caller gets a `RoomBusyException`.
- A small middleware in `src/Tradeground.Api/Program.cs` turns `RoomBusyException` into
  **503 Service Unavailable with `Retry-After: 1`**, instead of a 500.
- `RoomActor` (Market Maker) and `HistoryRoomActor` (`src/Tradeground.Api/History/HistoryRoomActor.cs`)
  both derive from the same tested `Actor<TRoom>`.

## Consequences

- No locks, no deadlocks, no races inside game logic, and a strict per-room order of events.
- Different rooms run in parallel, because each has its own worker.
- Backpressure: a flood of requests cannot grow memory without limit; it gets a fast, honest "busy".
- Reads queue on the same worker as writes, so a flood of cheap reads can still fill a mailbox. The
  global per-client API limit (ADR-0014) exists partly for this reason.
- Room state lives in one process's memory. That is why the app runs at most one replica (ADR-0008).
  Scaling out would need sticky routing per room or state moved out of process.

## Alternatives considered

- **A `lock` per room**: simple at first, but every code path must remember to take it, `await` is not
  allowed inside a `lock`, and threads block while waiting.
- **`SemaphoreSlim` per room**: async-friendly, but still easy to forget, and waiting callers queue
  without any limit.
- **An unbounded channel**: never refuses work, so a slow room under attack would use up the container's
  0.5 GB of memory instead of saying "busy".
- **Waiting for space (`WriteAsync`)**: holds the request open, tying up server resources for exactly the
  client that is overloading the room.
- **Orleans or Akka.NET**: full actor frameworks with distribution built in, but far more than one small
  server needs, and they would hide the idea this project is meant to show.
