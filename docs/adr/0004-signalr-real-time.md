# ADR-0004: SignalR for real-time updates, REST for commands

## Status

Accepted. In place since the first commit (`ff0c5a2`).

## Context

In Market Maker every player must see the order book, trades, clues and the settlement as soon as they
happen. In Trade Through History the server reveals a new candle on a timer and the computer traders
trade, and every player in the room must see it at the same time. The browser needs to be told; it
cannot know when to ask.

## Decision

- **Commands go over REST** (minimal API endpoints in `src/Tradeground.Api/Endpoints/RoomEndpoints.cs`
  and `src/Tradeground.Api/History/HistoryEndpoints.cs`). Each is an ordinary HTTP request with a status
  code, ProblemDetails errors and its own rate-limit policy (ADR-0014).
- **Events go over SignalR**. `MarketHub` (`src/Tradeground.Api/Hubs/MarketHub.cs`) has two methods,
  `Subscribe` and `SubscribeHistory`, which add the connection to a group per room (`room:{CODE}`) and
  return the current state, so a client starts in sync. After a command changes a room, the endpoint
  broadcasts through `IHubContext<MarketHub>`; `HistoryTicker` does the same for each candle.
- Event names live in one place, `MarketEvents` and `HistoryEvents` in
  `src/Tradeground.Contracts/Protocol.cs`, shared with the browser.
- The Blazor pages (`Room.razor`, `HistoryGame.razor`) use the .NET SignalR client with
  `WithAutomaticReconnect()` and re-subscribe after a reconnect.
- Azure ingress uses `transport: 'auto'` (`infra/main.bicep`) so WebSocket upgrades work.

## Consequences

- Updates arrive in milliseconds without polling.
- SignalR picks the best transport (WebSockets, then Server-Sent Events, then long polling) and handles
  reconnects, so the app does not have to.
- Keeping commands on REST means each one can be rate limited, validated and tested with a plain
  `HttpClient`, and errors use normal HTTP status codes.
- Groups live in one server's memory. With more than one replica, a Redis backplane (or Azure SignalR
  Service) would be needed. This is another reason for `maxReplicas: 1` (ADR-0008).
- A client that misses an event while disconnected must refetch state; the subscribe methods return a
  full snapshot for this reason.

## Alternatives considered

- **Polling**: simple, but either slow (long intervals) or wasteful (short ones), and it multiplies load
  on each room's single worker (ADR-0003).
- **Raw WebSockets**: full control, but the app would have to write its own message framing, groups,
  reconnects and fallbacks.
- **Server-Sent Events only**: fine for one-way pushes, but no built-in groups or .NET client, and the
  reconnect logic would be hand-written.
- **Sending commands over the hub too**: fewer round trips, but loses per-endpoint rate limiting, HTTP
  status codes and easy testing.
