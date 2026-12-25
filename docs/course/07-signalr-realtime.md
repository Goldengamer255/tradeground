# Lesson 07: SignalR and real time

> Time: about 25 minutes. You need lesson 06 (endpoints, actors). This lesson covers how the server
> tells every browser in a room "something just changed" the instant it happens.

## In one sentence

Tradeground uses REST for actions ("place my order") and SignalR for pushes ("the book just changed"),
where each browser joins its room's **group** on a shared hub, **subscribes before fetching** the
current state so no event can fall in the gap, ignores anything older than what it already has, and
catches up again after every reconnect.

---

## Part A: The ideas

### A1. The problem: how does my screen find out?

Alice places an order. Bob is looking at the same order book. How does Bob's screen update?

HTTP on its own is **request and response**: the server can only answer when the browser asks. It can't
start a conversation. So Bob's browser has to find out somehow.

### A2. Option 1: polling ("are we there yet?")

Bob's browser asks every second: "Anything new? Anything new? Anything new?"

```
Browser:  GET /book ... GET /book ... GET /book ... GET /book ...
Server:   same      ... same      ... CHANGED!  ... same      ...
```

Like a child in the back seat asking "are we there yet?" every few seconds. It works, but:

- Most requests are wasted (nothing changed).
- Updates arrive **late** (up to one polling interval).
- 30 players polling every second is 30 requests a second per room, for nothing.

**Long polling** is a cleverer version: the browser asks, and the server **holds the request open**
until something changes (or a timeout), then answers; the browser immediately asks again. Fewer wasted
requests, but still a new HTTP request per update.

### A3. Option 2: WebSockets (a phone call)

A **WebSocket** starts as an HTTP request and then "upgrades" into a **permanent two-way connection**.
Either side can send a message at any time.

```
Browser  <=========== one open connection ===========>  Server
            "book changed"  <--
            "trade"         <--
            "subscribe"     -->
```

Like switching from sending letters to an open phone call. Updates arrive in milliseconds, with no
wasted requests.

### A4. SignalR: WebSockets with the hard parts done

Raw WebSockets just send bytes. You'd have to build message formats, reconnecting, "send to everyone in
room K7M2QX", and a fallback for networks that block WebSockets. **SignalR** is the .NET library that
does all that:

- **Transports**: it negotiates the best one: WebSockets, then Server-Sent Events, then long polling as
  a fallback.
- **Hubs**: the browser can call server methods by name (like an RPC), and the server can call browser
  handlers by name.
- **Groups**: named sets of connections. "Send to group `room:K7M2QX`" reaches everyone in that room.
- **Automatic reconnect** on the client.
- **Serialisation**: messages are JSON (with enums as words, like the REST API).

If you've used **Socket.IO** with Node, SignalR is the .NET equivalent: `io.to(room).emit(...)` is
`Clients.Group(room).SendAsync(...)`, and `socket.on("event", ...)` is `hub.On<T>("event", ...)`.

### A5. REST for actions, SignalR for pushes

Tradeground deliberately uses both:

| | REST (HTTP) | SignalR |
|---|---|---|
| Used for | Actions and private data | Public, live updates |
| Examples | place or cancel an order, join, settle, "my account" | new book, trades, news, new candle, game finished |
| Why | Clear status codes and errors, easy to test, the key goes in a header | Instant, one message reaches everyone |

Pushed messages only ever contain **public** information (the book without trader ids, the public trade
tape). Anything private, like your cash and open orders, you fetch over REST **with your key**.

---

## Part B: The server side

### B1. Switching SignalR on

```csharp
builder.Services
    .AddSignalR()
    .AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
```
From [`Program.cs` lines 19-21](../../src/Tradeground.Api/Program.cs#L19-L21).

```csharp
app.MapHub<MarketHub>(MarketEvents.HubPath);
```
From [`Program.cs` line 91](../../src/Tradeground.Api/Program.cs#L91). `HubPath` is `"/hubs/market"`.

### B2. The hub: one class, two subscribe methods

```csharp
public sealed class MarketHub(RoomRegistry rooms, HistoryRoomRegistry historyRooms, TimeProvider time) : Hub
{
    public static string GroupFor(string code) => $"room:{code.ToUpperInvariant()}";

    /// <summary>Joins the room's broadcast group and returns the current book so the client starts in sync.</summary>
    public async Task<BookSnapshot> Subscribe(string code)
    {
        if (!rooms.TryGet(code, out var room))
        {
            throw new HubException("Room not found.");
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, GroupFor(room.Code));
        return await room.Ask(r => r.Snapshot());
    }
```
From [`MarketHub.cs` lines 13-27](../../src/Tradeground.Api/Hubs/MarketHub.cs#L13-L27).

Line by line:

1. A hub is a class that inherits from `Hub`. Its services come in through a primary constructor (DI).
2. `GroupFor` names the group: `room:K7M2QX`. Upper-casing means "k7m2qx" and "K7M2QX" land in the same
   group.
3. `Subscribe` is a method the **browser calls by name**.
4. Unknown room: throw a `HubException`. That's the one exception type SignalR sends back to the client
   with its message (other exceptions are hidden, so internal details don't leak).
5. **First** add this connection to the room's group...
6. ...**then** read the current book through the room's actor and return it.

The order of steps 5 and 6 is the whole trick of this lesson. Part C explains why.

Trade Through History has its own method and its **own group name**, so the two games never see each
other's messages:

```csharp
public async Task<HistoryRoomView> SubscribeHistory(string code)
{
    if (!historyRooms.TryGet(code, out var room))
    {
        throw new HubException("Room not found.");
    }

    await Groups.AddToGroupAsync(Context.ConnectionId, HistoryTicker.GroupFor(room.Code));
    return await room.Ask(r => r.ToView(room, time.GetUtcNow()));
}
```
From [`MarketHub.cs` lines 33-42](../../src/Tradeground.Api/Hubs/MarketHub.cs#L33-L42), with
`GroupFor` giving `history:K7M2QX` ([`HistoryTicker.cs` line 27](../../src/Tradeground.Api/History/HistoryTicker.cs#L27)).

### B3. Pushing from anywhere: `IHubContext<MarketHub>`

The hub class only runs when a browser calls it. To push from an **endpoint** or the **game clock**, you
inject `IHubContext<MarketHub>`, which can send to any group at any time:

```csharp
if (o.Result.Status != OrderStatus.Rejected)
{
    var group = hub.Clients.Group(MarketHub.GroupFor(room.Code));
    await group.SendAsync(MarketEvents.BookUpdated, o.Snapshot);
    if (o.Result.Trades.Count > 0)
    {
        var tape = o.Result.Trades.Select(t => t.ToPublic()).ToList();
        await group.SendAsync(MarketEvents.TradesExecuted, tape);
    }
}
```
From [`RoomEndpoints.cs` lines 192-201](../../src/Tradeground.Api/Endpoints/RoomEndpoints.cs#L192-L201).

`SendAsync("bookUpdated", snapshot)` means: "every browser in this group, call your `bookUpdated` handler
with this snapshot". Rejected orders change nothing, so nothing is pushed. Trades go out through
`ToPublic()`, which drops the trader ids (which are seat keys).

The History ticker pushes each new candle the same way:

```csharp
await group.SendAsync(HistoryEvents.CandleRevealed, tick.Candle, room.Stopping);
if (tick.Trades.Count > 0)
{
    await group.SendAsync(HistoryEvents.TradesExecuted, tick.Trades, room.Stopping);
}

if (tick.Final is { } final)
{
    await group.SendAsync(HistoryEvents.Finished, final, room.Stopping);
```
From [`HistoryTicker.cs` lines 74-82](../../src/Tradeground.Api/History/HistoryTicker.cs#L74-L82).

Notice the pushes happen **after** `room.Ask(...)` returns, outside the room's worker. The room's state
is computed inside the actor; the network sending happens outside, so a slow connection never holds up
the room.

### B4. Every event, in one table

The names are constants in [`Protocol.cs`](../../src/Tradeground.Contracts/Protocol.cs), shared by
server and browser so nobody mistypes `"bookUpdated"`.

**Market Maker** (group `room:CODE`):

| Event | Payload | Sent when |
|---|---|---|
| `bookUpdated` | `BookSnapshot` | an order is accepted, an order is cancelled, the round is settled |
| `tradesExecuted` | list of `PublicTrade` | an order traded |
| `clueRevealed` | `ClueView` | the host reveals news |
| `playerJoined` | new player count (`int`) | someone joins |
| `roundSettled` | `SettlementView` | the host ends the round |

**Trade Through History** (group `history:CODE`):

| Event | Payload | Sent when |
|---|---|---|
| `historyCandle` | `HistoryCandleEvent` (candle number, candle, price, the house's new book, time left) | the clock plays a candle |
| `historyBook` | `BookSnapshot` | a player's order is accepted or cancelled |
| `historyTrades` | list of `PublicTrade` | an order or a candle caused trades |
| `historyRoom` | `HistoryRoomView` | someone joins the lobby, or the host starts the game |
| `historyFinished` | `HistoryRoomView` with results and the reveal | the last candle is played |

`HistoryCandleEvent` carries everything that changes on a new candle in one message:

```csharp
/// <summary>Pushed on every new candle: the candle, the new price, the house's fresh prices and the time left.</summary>
public sealed record HistoryCandleEvent(int Played, CandleView Candle, long Price, BookSnapshot Book, long MillisecondsLeft);
```
From [`HistoryContracts.cs` lines 126-127](../../src/Tradeground.Contracts/HistoryContracts.cs#L126-L127).

---

## Part C: The browser side

The two game pages, [`Room.razor`](../../src/Tradeground.Web/Pages/Room.razor) (Market Maker) and
[`HistoryGame.razor`](../../src/Tradeground.Web/Pages/HistoryGame.razor), connect the same way. We'll
use `HistoryGame.razor`.

### C1. Build the connection and register handlers first

```csharp
hub = new HubConnectionBuilder()
    .WithUrl(Nav.ToAbsoluteUri(MarketEvents.HubPath))
    .WithAutomaticReconnect()
    .AddJsonProtocol(o =>
    {
        o.PayloadSerializerOptions.TypeInfoResolverChain.Insert(0, TradegroundJsonContext.Default);
        o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    })
    .Build();

hub.On<HistoryCandleEvent>(HistoryEvents.CandleRevealed, e => OnUi(() => ApplyCandle(e)));
hub.On<BookSnapshot>(HistoryEvents.BookUpdated, b => OnUi(() => ApplyBook(b)));
hub.On<List<PublicTrade>>(HistoryEvents.TradesExecuted, trades => OnUi(() => MergeTape(trades)));
hub.On<HistoryRoomView>(HistoryEvents.RoomChanged, view => OnUi(() => Apply(view)));
hub.On<HistoryRoomView>(HistoryEvents.Finished, view => OnUi(() =>
{
    Apply(view);
    _ = Refresh();
}));
```
From [`HistoryGame.razor` lines 823-841](../../src/Tradeground.Web/Pages/HistoryGame.razor#L823-L841).

- `WithUrl`: the hub's address on the same origin that served the app.
- `WithAutomaticReconnect()`: if the connection drops, try again automatically (by default after 0, 2,
  10 and 30 seconds).
- `AddJsonProtocol(...)`: use the **source-generated** JSON context from Contracts, which survives the
  browser build's trimming (lesson 09), and enums as words.
- `hub.On<T>("name", handler)`: "when the server sends `name`, turn the JSON into a `T` and run this".
  Registered **before** connecting, so no early message is missed.

`OnUi` hands each change to Blazor and asks it to redraw:

```csharp
private Task OnUi(Action change) => InvokeAsync(() =>
{
    change();
    StateHasChanged();
});
```
From [`HistoryGame.razor` lines 889-893](../../src/Tradeground.Web/Pages/HistoryGame.razor#L889-L893).

`StateHasChanged()` is Blazor's "re-render me", like calling `setState` in React. `InvokeAsync` makes sure
the change runs in the component's own context.

### C2. Connect, then catch up

```csharp
try
{
    await hub.StartAsync();
    await CatchUp();
}
catch (HttpRequestException)
{
    Toasts.Show("Live updates are unavailable. Refresh the page to try again.");
}
```
From [`HistoryGame.razor` lines 859-867](../../src/Tradeground.Web/Pages/HistoryGame.razor#L859-L867).

```csharp
/// <summary>Subscribe first, then fetch: nothing can happen in between that we'd miss.</summary>
private async Task<bool> CatchUp()
{
    try
    {
        Apply(await hub!.InvokeAsync<HistoryRoomView>(HistoryEvents.Subscribe, Code));
    }
    catch (HubException)
    {
        closing = true;
        ShowMessage("This game has closed", "Games are kept for a while after they end, and the server restarts end every game in progress.");
        StateHasChanged();
        return false;
    }

    await Refresh();
    return true;
}
```
From [`HistoryGame.razor` lines 870-887](../../src/Tradeground.Web/Pages/HistoryGame.razor#L870-L887).

`InvokeAsync<T>("SubscribeHistory", code)` calls the hub method from B2 and waits for its return value:
the room as it is now. Then `Refresh()` fetches the room and **your own account** over REST (your
account is private, so it goes over REST with your key). A `HubException` means the room no longer
exists: rooms live in server memory, so a server restart ends them, and the page says so plainly.

### C3. Why "subscribe before fetching"?

This is the most important idea in the lesson. Compare the two orders.

**Wrong order: fetch, then subscribe.**

```
time ->
browser:  GET room state ........ (state at t1 arrives) ...... subscribe to group ......
server:              t1: state read        t2: CANDLE 31 pushed to group   t3: you're in the group
                                                   ^
                                         you weren't in the group yet: MISSED, forever
```

Between reading the state and joining the group, there's a gap. Anything pushed in that gap (candle
31, a trade) is lost. Your screen shows candle 30 until the next push, or worse, misses a trade on the
tape for good.

**Right order: subscribe, then fetch.**

```
time ->
browser:  subscribe ............................................ (state arrives)
server:   t1: you're in the group     t2: CANDLE 31 pushed (you get it)    t3: state read (includes 31)
```

Once you're in the group **first**, every later change reaches you. The state you then read is at least
as new as anything you missed before joining. The worst case is that you receive something **twice**
(once as a push, once inside the state), and that's easy to handle (C4). Missing something is not.

The hub does it in the right order on the server (join the group, then `room.Ask` for the state), and
the browser does it in the right order too (subscribe, then REST).

Rule: **a duplicate is harmless; a gap is a bug.** So design for duplicates.

### C4. Handling duplicates and messages that arrive out of order

Pushes from different requests can arrive in any order, and pushes and REST replies can cross on the
wire. So every handler only moves **forward**.

**Book snapshots** carry `LastSequence` from the engine (lesson 03). An older snapshot is ignored:

```csharp
private void ApplyBook(BookSnapshot snapshot, bool force = false)
{
    if (force || snapshot.LastSequence >= book.LastSequence)
    {
        book = snapshot;
    }
}
```
From [`HistoryGame.razor` lines 997-1003](../../src/Tradeground.Web/Pages/HistoryGame.razor#L997-L1003).

**Trades** are merged by sequence number, so a trade seen twice is kept once:

```csharp
private void MergeTape(IEnumerable<PublicTrade> trades)
{
    var seen = tape.Select(t => t.Sequence).ToHashSet();
    tape = tape.Concat(trades.Where(t => !seen.Contains(t.Sequence)))
        .OrderByDescending(t => t.Sequence)
        ...
```
From [`HistoryGame.razor` lines 1005-1009](../../src/Tradeground.Web/Pages/HistoryGame.razor#L1005-L1009).

**Room views** are ignored if they're behind (an earlier phase, or fewer candles played):

```csharp
// Ignore a view older than what we already have (pushes and replies can cross on the wire).
if (room is not null && (view.Phase < room.Phase || (view.Phase == room.Phase && view.Played < room.Played)))
{
    return;
}
```
From [`HistoryGame.razor` lines 915-919](../../src/Tradeground.Web/Pages/HistoryGame.razor#L915-L919).

**Candles** are appended only if they're exactly the next one; anything else triggers a full refresh
over REST, which fills any gap:

```csharp
if (e.Played == room.Played + 1)
{
    candles.Add(e.Candle);
    ...
}

// Standings, the tape and the player's own account change with every candle: fetch them once.
_ = Refresh();
```
From [`HistoryGame.razor` lines 984-994](../../src/Tradeground.Web/Pages/HistoryGame.razor#L984-L994).

This is the same idea as **idempotent** message handling in real trading systems: sequence numbers let
a receiver detect gaps and duplicates.

### C5. Reconnects

Wi-Fi blips. Phones sleep. The app handles all three connection events:

```csharp
hub.Reconnecting += _ => OnUi(() => Toasts.Show("Connection lost. Reconnecting…"));
hub.Reconnected += _ => InvokeAsync(async () =>
{
    if (await CatchUp())
    {
        Toasts.Show("Reconnected.");
    }
});
hub.Closed += _ => OnUi(() =>
{
    if (!closing)
    {
        Toasts.Show("Lost connection to the game. Refresh the page to carry on.");
    }
});
```
From [`HistoryGame.razor` lines 843-857](../../src/Tradeground.Web/Pages/HistoryGame.razor#L843-L857).

Why call `CatchUp()` again after reconnecting?

1. A reconnected SignalR client gets a **new connection id**. Group membership belonged to the old
   connection, so the browser must **join the group again**.
2. Anything pushed while you were offline is gone. Subscribing and then fetching fresh state (C3) covers
   the whole outage in one step.

`Closed` fires when automatic reconnecting gives up; the toast tells the player what to do.

### C6. Your private data comes over REST

When a Market Maker book update arrives, the page refreshes the player's own account:

```csharp
private void ApplyBook(BookSnapshot snapshot)
{
    // Pushes from different requests can arrive out of order; never go backwards.
    if (snapshot.LastSequence < book.LastSequence)
    {
        return;
    }

    book = snapshot;
    _ = RefreshMe();
}
```
From [`Room.razor` lines 544-554](../../src/Tradeground.Web/Pages/Room.razor#L544-L554).

The push says "something changed" for everyone; each player then asks for **their own** cash and orders
with their key. The broadcast never contains anyone's private data.

### C7. How it's tested

An integration test connects a real SignalR client to the in-memory test server, subscribes, places an
order over REST, and waits for the push:

```csharp
var update = new TaskCompletionSource<BookSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
connection.On<BookSnapshot>(MarketEvents.BookUpdated, snapshot => update.TrySetResult(snapshot));
await connection.StartAsync();

var initial = await connection.InvokeAsync<BookSnapshot>(MarketEvents.Subscribe, room.Code);
initial.Bids.ShouldBeEmpty();

await PlaceOrderAsync(client, room.Code, alice.TraderKey, new PlaceOrderRequest(Side.Buy, OrderType.Limit, 3, 25));

var pushed = await update.Task.WaitAsync(TimeSpan.FromSeconds(10));
pushed.Bids.ShouldHaveSingleItem().ShouldBe(new DepthLevel(25, 3, 1));
pushed.LastSequence.ShouldBeGreaterThan(initial.LastSequence);
```
From [`RoomApiTests.cs` lines 125-136](../../tests/Tradeground.Api.Tests/RoomApiTests.cs#L125-L136).

The test uses `HttpTransportType.LongPolling` (line 120), the simplest transport to run against the
in-memory test server. `WaitAsync(10 seconds)` stops the test hanging forever if the push never comes.
[`HistoryApiTests.cs` lines 313-340](../../tests/Tradeground.Api.Tests/HistoryApiTests.cs#L313-L340)
does the same for candles, moving the fake clock forward by exactly one interval.

### C8. A limit worth knowing: one server

SignalR groups live in the server's **memory**. If two copies of the server ran, a player connected to
copy A wouldn't get messages sent from copy B. That's one reason Tradeground runs as a single replica
(lesson 12). The README's roadmap lists a **Redis backplane**, which relays messages between servers so
groups work across all of them.

---

## Your turn

### Exercise 1: Watch the messages in your browser

1. Run the app and start a solo Trade Through History game.
2. Open developer tools, Network tab, filter by "WS" (WebSockets). Click the `/hubs/market` connection
   and open its Messages tab.
3. Find: the `SubscribeHistory` call you sent, its reply, and a few `historyCandle` pushes. Place an
   order and find the `historyBook` push.

<details><summary>Hint</summary>

Before the WebSocket you'll see a `negotiate` request (SignalR agreeing on a transport). Each frame is
JSON ending with an invisible separator character. Pushes look like
`{"type":1,"target":"historyCandle","arguments":[{...}]}`. `type` 1 is an invocation, `target` is the
event name, `arguments` the payload.
</details>

### Exercise 2: Test that news reaches every subscriber

In [`RoomApiTests.cs`](../../tests/Tradeground.Api.Tests/RoomApiTests.cs), write a test: create a room,
connect a SignalR client, register a handler for `MarketEvents.ClueRevealed`, call `Subscribe`, then
reveal a clue as the host over REST (`POST /api/rooms/{code}/clues` with the host key). Assert the pushed
`ClueView` equals the one in the REST response.

<details><summary>Hint</summary>

Copy `Subscribers_receive_live_order_book_updates`. Change the handler to
`connection.On<ClueView>(MarketEvents.ClueRevealed, c => update.TrySetResult(c));` and get the REST
result with `SendAsync<ClueView>(client, HttpMethod.Post, $"/api/rooms/{room.Code}/clues", hostKey: room.HostKey)`.
Records have value equality, so `pushed.ShouldBe(news)` works.
</details>

### Exercise 3: Explain the gap, then see a reconnect

1. In `CatchUp`, imagine swapping the order: `await Refresh();` first, then the `SubscribeHistory` call.
   Write down a timeline (like C3) where a candle is missed. Don't commit the change.
2. Run a solo game. In developer tools, Network tab, set throttling to **Offline** for about 10 seconds,
   then back to **No throttling**. Watch for "Connection lost. Reconnecting…" then "Reconnected." and the
   chart jumping forward to catch up.

<details><summary>Hint</summary>

If your browser's Offline mode doesn't drop the WebSocket, put a breakpoint in the `Reconnected` handler
instead and stop and start the network adapter, or just trace the code: `Reconnected` calls `CatchUp()`,
which re-joins the group (new connection id) and then fetches fresh state over REST.
</details>

---

## Check yourself

1. Why is polling wasteful for a live order book?
2. What does `Clients.Group("room:K7M2QX").SendAsync("bookUpdated", snapshot)` do?
3. In `MarketHub.Subscribe`, why is the connection added to the group **before** the snapshot is read?
4. A snapshot arrives with `LastSequence` 41, but the page already shows 45. What happens, and why?
5. Why must the browser subscribe again after a reconnect?

<details><summary>Answers</summary>

1. Most requests find nothing new, updates arrive up to one interval late, and every player multiplies
   the load.
2. Every connection in that room's group has its `bookUpdated` handler called with the snapshot.
3. So nothing can happen between reading the state and joining the group. Joining first means any later
   change is pushed to you; at worst you get a duplicate, which is harmless.
4. It's ignored, because it's older than what's shown. Pushes can arrive out of order, and the page must
   never go backwards.
5. The reconnected client has a new connection id and the old group membership is gone; also anything
   pushed during the outage was missed, so it re-subscribes and fetches fresh state.
</details>

---

## Interview questions

**"How do you push real-time updates to players?"**

> "SignalR. There's one hub; each browser calls `Subscribe` with its room code, which adds the
> connection to a group named after the room and returns the current state. Endpoints and the game clock
> inject `IHubContext` and push events like `bookUpdated` or `historyCandle` to that group. Actions still
> go over REST, because status codes and errors are clearer there, and pushes only contain public data;
> each player fetches their own account over REST with their key."

**"How do you make sure a client never misses an update?"**

> "Subscribe before fetching. The hub joins the group first and only then reads the state through the
> room's actor, so anything that happens afterwards is pushed to you. The cost is that you might see the
> same change twice, so every handler is idempotent: book snapshots carry the engine's sequence number and
> older ones are dropped, trades are merged by sequence, and a candle that isn't exactly the next one
> triggers a full refresh."

**"What happens when a connection drops?"**

> "The client uses automatic reconnect and shows a 'Reconnecting' message. On reconnect it gets a new
> connection id, so it runs the same catch-up again: subscribe to the group, then fetch fresh state, which
> covers anything missed during the outage. If the room no longer exists, because rooms live in memory
> and a restart clears them, the hub throws a `HubException` and the page says the game has closed."

**"WebSockets vs polling vs SignalR?"**

> "Polling asks repeatedly, so it's wasteful and laggy. Long polling holds a request open until there's
> news. WebSockets give a persistent two-way connection, so the server can push instantly. SignalR sits on
> top: it negotiates WebSockets, Server-Sent Events or long polling, and adds hubs, groups, reconnects and
> serialisation. My integration tests actually use the long polling transport against the in-memory test
> server."

**"How would you scale this to more than one server?"**

> "Two things are in memory: the rooms and SignalR groups. For groups, a backplane such as Redis relays
> messages between servers; that's on my roadmap. For rooms, each room would need a home server, routing
> players by room code to the right one, or the state would have to move out of memory. For now it runs
> as a single replica that scales to zero, which is the honest trade-off for a free deployment."

---

## Words to know

| Word | Meaning |
|---|---|
| **Polling** | Asking the server repeatedly whether anything changed. |
| **Long polling** | The server holds each request open until there's news. |
| **WebSocket** | A persistent, two-way connection between browser and server. |
| **Server-Sent Events** | A one-way stream of messages from server to browser. |
| **SignalR** | .NET's real-time library: transports, hubs, groups, reconnects. |
| **Hub** | A server class whose methods clients call by name, and that pushes to clients. |
| **Group** | A named set of connections that receive the same messages. |
| **`IHubContext`** | Lets code outside the hub push messages to clients. |
| **Connection id** | SignalR's id for one connection; changes on reconnect. |
| **Subscribe before fetch** | Join the update stream first, then read the state, so nothing is missed. |
| **Idempotent handler** | Handling the same message twice has the same effect as once. |
| **Sequence number** | An increasing number that orders events and reveals gaps and duplicates. |
| **Backplane** | A shared message bus so several servers can deliver to the same groups. |

---

Previous: [Lesson 06: The API](06-the-api.md) | Next: [Lesson 08: SQL, EF Core and Identity](08-sql-ef-core-identity.md)
