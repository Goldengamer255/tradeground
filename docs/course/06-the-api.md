# Lesson 06: The API

> Time: about 30 minutes. Part A is HTTP itself (useful in every web job). Parts B to D are ASP.NET
> Core in this repo. Part E, the actor model, is the part interviewers love most.

## In one sentence

The API is an ASP.NET Core server that receives HTTP requests, finds out who you are from a secret key
in a header, hands the work to the right game room's **actor** (one mailbox, one worker, so the room
never needs locks), and replies with a status code and JSON.

---

## Part A: HTTP in plain English

### A1. A request and a response

HTTP is a conversation of letters. The browser sends a **request**; the server sends back a
**response**. Here's a real one from Tradeground, placing an order:

```
POST /api/rooms/K7M2QX/orders HTTP/1.1            <- method + path
Host: localhost:5080                               <- headers: extra information
Content-Type: application/json
X-Trader-Key: 9F1C...E2                            <- your secret seat key

{"side":"Buy","type":"Limit","quantity":5,"limitPrice":34}     <- body (JSON)
```

```
HTTP/1.1 200 OK                                    <- status code
Content-Type: application/json; charset=utf-8
Content-Security-Policy: default-src 'self'; ...

{"orderId":3,"status":"Resting","filledQuantity":0,"restingQuantity":5,"fills":[],"rejectReason":null}
```

Four parts to remember: **method**, **path**, **headers**, **body**.

### A2. Methods: the verb

| Method | Meaning | Tradeground example |
|---|---|---|
| **GET** | Read something. Changes nothing. | `GET /api/rooms/{code}/book` |
| **POST** | Create something or do an action. | `POST /api/rooms` (create a room), `POST .../orders` |
| **DELETE** | Remove something. | `DELETE /api/rooms/{code}/orders/{id}` (cancel) |

GET should never change anything, so it's safe to repeat (refreshing a page). That's why
`GET /api/charts/mine` has the comment "Looking never changes anything."

### A3. Status codes: the result in a number

| Code | Name | When Tradeground uses it |
|---|---|---|
| **200** | OK | It worked; here's the data. |
| **201** | Created | A new room or game was made; the `Location` header says where. |
| **204** | No Content | It worked; nothing to send back (a cancel). |
| **400** | Bad Request | The request itself is malformed (unknown mode, a bad time limit). |
| **401** | Unauthorized | Missing or wrong seat key. |
| **404** | Not Found | No such room, or no such order to cancel. |
| **409** | Conflict | Can't do that right now ("The round is over", "No more clues"). |
| **503** | Service Unavailable | Too busy; try again (with a `Retry-After` header). |

Rule of thumb: **2xx** you're fine, **4xx** the caller did something wrong, **5xx** the server has a
problem.

An important design choice: **a rejected order is a 200**, not a 400. Why?

```csharp
// A rejected order is a normal business outcome (like an exchange reject message), so it is
// 200 OK with Status = Rejected. 400 is reserved for requests that are malformed.
return Results.Ok(o.Result.ToResponse());
```
From [`RoomEndpoints.cs` lines 226-228](../../src/Tradeground.Api/Endpoints/RoomEndpoints.cs#L226-L228).

"You don't have enough cash" isn't a broken request. It's a perfectly good request with a "no" answer,
like an exchange's reject message.

### A4. JSON, and enums as words

JSON is the body format both sides agree on. One setting in `Program.cs` makes enums travel as words:

```csharp
// Enums travel as "Buy"/"Sell" instead of 0/1: readable, and safe if the enum is reordered.
builder.Services.Configure<JsonOptions>(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
```
From [`Program.cs` lines 18-19](../../src/Tradeground.Api/Program.cs#L18-L19).

If enums were numbers and someone added a value in the middle of `Side`, `1` would suddenly mean
something else. Words can't drift like that.

---

## Part B: ASP.NET Core and `Program.cs`

If you've used **Express**, you already know the shape:

| Express | ASP.NET Core |
|---|---|
| `const app = express()` | `var builder = WebApplication.CreateBuilder(args); ... var app = builder.Build();` |
| `app.use(middleware)` | `app.Use(...)`, `app.UseStaticFiles()` |
| `app.post('/api/rooms', handler)` | `app.MapPost("/api/rooms", handler)` |
| `express.Router()` | `app.MapGroup("/api/rooms")` |
| `res.status(404).json(...)` | `return Results.NotFound();` |
| `app.listen(5080)` | `app.Run();` |

"Minimal APIs" is the name for this style: just `MapGet`, `MapPost` and functions, no controller
classes.

[`Program.cs`](../../src/Tradeground.Api/Program.cs) has three sections. Open it alongside.

### B1. Register services (dependency injection)

```csharp
var builder = WebApplication.CreateBuilder(args);
...
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(_ => ModeCatalog.LoadBuiltIn());
builder.Services.AddSingleton<RoomRegistry>();
builder.Services.AddSingleton(_ => ChartLibrary.LoadBuiltIn());
builder.Services.AddSingleton<ChartRunStore>();
builder.Services.AddSingleton<ChartHighlights>();
builder.Services.AddSingleton(_ => HistoryLibrary.LoadBuiltIn());
builder.Services.AddSingleton<HistoryRoomRegistry>();
builder.Services.AddSingleton<HistoryTicker>();
builder.Services.AddSingleton<IGameRecords, NoGameRecords>();
builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks();

builder.AddAccounts();
```
From [`Program.cs` lines 16-40](../../src/Tradeground.Api/Program.cs#L16-L40).

Everything is a **singleton** (one instance for the whole app): the registries hold every live room in
memory, so there must be exactly one of each. `AddAccounts()` (an extension method, lesson 02) adds the
database and sign-in only if a connection string exists, and then **replaces** `NoGameRecords` with the
real `EfGameRecords` (lesson 08).

### B2. The middleware pipeline

Middleware is a chain of functions every request passes through, **in order**, like airport security
checkpoints. Each can act before and after the next one.

```csharp
var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

// Turns a full room mailbox into 503 + Retry-After instead of a 500.
app.Use(async (context, next) =>
{
    try
    {
        await next(context);
    }
    catch (RoomBusyException)
    {
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        context.Response.Headers.RetryAfter = "1";
    }
});
```
From [`Program.cs` lines 47-64](../../src/Tradeground.Api/Program.cs#L47-L64).

That custom middleware wraps **everything after it** in a `try`. If any endpoint throws
`RoomBusyException` (a full mailbox, Part E), the request becomes a polite 503 with "try again in 1
second" instead of a 500 error. One place, every endpoint covered.

Next, security headers on every response (lesson 11 goes deeper):

```csharp
headers.ContentSecurityPolicy =
    "default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; img-src 'self' data:; " +
    "base-uri 'self'; form-action 'self'; frame-ancestors 'none'";
headers.XContentTypeOptions = "nosniff";
headers["Referrer-Policy"] = "no-referrer";
```
From [`Program.cs` lines 67-71](../../src/Tradeground.Api/Program.cs#L67-L71).

Then the Blazor app's static files, then accounts, then the routes.

### B3. Map the routes

```csharp
app.MapHealthChecks("/health");
app.MapHub<MarketHub>(MarketEvents.HubPath);
app.MapRoomEndpoints();
app.MapChartEndpoints();
app.MapAccountEndpoints();
app.MapHistoryEndpoints();

// Unknown API addresses are a 404, never the web page. Every other unknown address loads the app,
// whose router handles it (/chart, /play/ABC123 ...), so deep links and refreshes work.
app.MapFallback("/api/{**path}", () => Results.NotFound());
app.MapFallbackToFile("index.html");

app.Run();
```
From [`Program.cs` lines 89-101](../../src/Tradeground.Api/Program.cs#L89-L101).

- `/health` lets Azure check the app is alive (lesson 12).
- `/hubs/market` is the SignalR hub (lesson 07).
- Each feature maps its own routes in its own file.
- The two fallbacks: a wrong **API** address is a real 404 (so a typo in a fetch doesn't silently get an
  HTML page back), and any other address returns the Blazor app, whose own router shows the right page.
  That's what makes refreshing `/history/ABC123` work.

---

## Part C: Endpoints

### C1. Routes in groups

```csharp
public static IEndpointRouteBuilder MapRoomEndpoints(this IEndpointRouteBuilder app)
{
    var api = app.MapGroup("/api");

    api.MapGet("/modes", (ModeCatalog modes) => modes.All.Select(m => m.ToSummary()));

    var rooms = api.MapGroup("/rooms");
    rooms.MapPost("/", CreateRoom);
    rooms.MapGet("/{code}", GetRoom);
    rooms.MapPost("/{code}/players", JoinRoom);
    rooms.MapGet("/{code}/book", GetBook);
    rooms.MapGet("/{code}/me", GetAccount);
    rooms.MapPost("/{code}/orders", PlaceOrder);
    rooms.MapDelete("/{code}/orders/{orderId:long}", CancelOrder);
    rooms.MapPost("/{code}/clues", RevealClue);
    rooms.MapPost("/{code}/settlement", Settle);

    return app;
}
```
From [`RoomEndpoints.cs` lines 26-44](../../src/Tradeground.Api/Endpoints/RoomEndpoints.cs#L26-L44).

Read the routes like a menu. They follow **REST** style: nouns in the path (`rooms`, `players`,
`orders`), the verb in the method. `{code}` is a **route parameter**. `{orderId:long}` adds a
**constraint**: it only matches if it's a whole number, so `/orders/abc` is a 404 without your code
running.

The full list of endpoints is in the README's "API at a glance" table. The Trade Through History ones
live in [`HistoryEndpoints.cs`](../../src/Tradeground.Api/History/HistoryEndpoints.cs) and the Up or
Down ones in [`ChartEndpoints.cs`](../../src/Tradeground.Api/Charts/ChartEndpoints.cs).

### C2. How parameters get filled in (binding)

```csharp
private static async Task<IResult> PlaceOrder(
    string code,                    // from the route: {code}
    PlaceOrderRequest request,      // from the JSON body
    HttpRequest http,               // the raw request (for headers)
    RoomRegistry registry,          // from DI
    IHubContext<MarketHub> hub)     // from DI: lets an endpoint push SignalR messages
```
From [`RoomEndpoints.cs` lines 166-171](../../src/Tradeground.Api/Endpoints/RoomEndpoints.cs#L166-L171).

ASP.NET Core works out where each parameter comes from: names matching the route, complex types from
the body, registered services from DI, and special types like `HttpRequest` or `HttpContext`.

### C3. One endpoint, start to finish

```csharp
    if (!registry.TryGet(code, out var room))
    {
        return Results.NotFound();
    }

    var traderKey = http.Headers[TraderKeyHeader].ToString();
    var order = new OrderRequest(traderKey, request.Side, request.Type, request.Quantity, request.LimitPrice);

    // Validation, matching and the snapshot all happen in ONE work item, so the snapshot
    // reflects exactly the state right after this order. Nothing can sneak in between.
    var outcome = await room.Ask(r => r.IsPlayer(traderKey)
        ? (Result: r.Submit(order), Snapshot: r.Snapshot())
        : default((OrderResult Result, BookSnapshot Snapshot)?));

    if (outcome is not { } o)
    {
        return Results.Unauthorized();
    }

    if (o.Result.Status != OrderStatus.Rejected)
    {
        var group = hub.Clients.Group(MarketHub.GroupFor(room.Code));
        await group.SendAsync(MarketEvents.BookUpdated, o.Snapshot);
        ...
    }

    return Results.Ok(o.Result.ToResponse());
```
From [`RoomEndpoints.cs` lines 189-228](../../src/Tradeground.Api/Endpoints/RoomEndpoints.cs#L189-L228).

1. No such room: **404**.
2. Read the seat key from the header. The trader's id **is** their secret key.
3. Turn the wire shape (`PlaceOrderRequest` from Contracts) into the engine's `OrderRequest`.
4. `room.Ask(...)`: send one piece of work to the room's worker and wait for the answer (Part E). Inside
   it: check the key belongs to a player, submit, and take a snapshot, **all in one go**.
5. Not a player: **401**.
6. If the order did something, push the new book (and trades) to everyone in the room.
7. Reply **200** with the result mapped to a contract (`ToResponse`), never the raw engine object.

Notice the endpoint has **no game logic**. It translates HTTP into a room call and back. That's the
"thin controller" idea.

### C4. Only contracts leave the server

```csharp
/// <summary>
/// Turns game objects into the wire shapes in Tradeground.Contracts. This is the only place the two
/// meet: the domain can change freely, and only what is mapped here ever reaches a browser.
/// </summary>
```
From [`ContractMapping.cs` lines 9-12](../../src/Tradeground.Api/Endpoints/ContractMapping.cs#L9-L12).

For example, the public trade tape drops the trader ids:

```csharp
public static PublicTrade ToPublic(this Trade trade) => new(trade.Sequence, trade.Price, trade.Quantity, trade.AggressorSide);
```
From [`ContractMapping.cs` line 48](../../src/Tradeground.Api/Endpoints/ContractMapping.cs#L48).

A `Trade` has `BuyerId` and `SellerId`, and those ids **are seat keys**. If the API returned `Trade`
directly, everyone would see everyone's secret key. The mapping makes that impossible by accident.

---

## Part D: Seat keys, headers and constant-time comparison

### D1. Guests without accounts: a secret key per seat

Most players don't sign in. So when you create or join a room, the server gives you a random secret:

```csharp
/// <summary>128 random bits as hex: unguessable, so it can act as a bearer key.</summary>
public static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
```
From [`RoomRegistry.cs` lines 114-115](../../src/Tradeground.Api/Rooms/RoomRegistry.cs#L114-L115).

- `RandomNumberGenerator` is .NET's **cryptographic** random generator. Not SplitMix64 (lesson 04),
  which is predictable by design.
- 16 bytes = 128 bits = 2^128 possibilities. Guessing one is hopeless.
- A **bearer key** means "whoever bears (holds) it is allowed in", like a cinema ticket.

The browser keeps it in `sessionStorage` (one per tab, survives a refresh; a Market Maker **host** key
goes in `localStorage` instead, so closing the tab by accident doesn't lose the room, see
[`BrowserStorage.cs` lines 30-34](../../src/Tradeground.Web/Services/BrowserStorage.cs#L30-L34)) and sends
it on every request in a header:

| Header | Who has it | Lets you |
|---|---|---|
| `X-Trader-Key` | a Market Maker player | trade, see your account |
| `X-Host-Key` | the Market Maker host | reveal news, settle the round |
| `X-Chart-Key` | an Up or Down player | view and call your chart |
| `X-History-Key` | a Trade Through History player | trade, set stops |
| `X-History-Host-Key` | a friends game's host | start the game |

The names live in Contracts so both sides spell them the same
([`Protocol.cs` lines 4-20](../../src/Tradeground.Contracts/Protocol.cs#L4-L20)).

### D2. Why a header, not the URL?

URLs end up in places you don't control: browser history, server logs, and the `Referer` header sent to
other sites. A key in a URL leaks. A header isn't saved in history, and the security header
`Referrer-Policy: no-referrer` adds another layer.

### D3. Constant-time comparison: don't leak through timing

Here's the host check before revealing news:

```csharp
if (!Secrets.Matches(http.Headers[HostKeyHeader].ToString(), room.HostKey))
{
    return Results.Unauthorized();
}
```
From [`RoomEndpoints.cs` lines 269-272](../../src/Tradeground.Api/Endpoints/RoomEndpoints.cs#L269-L272).

And `Matches`:

```csharp
/// <summary>Constant-time comparison, so response timing can't leak how much of a key matched.</summary>
public static bool Matches(string? provided, string expected) =>
    provided is not null &&
    CryptographicOperations.FixedTimeEquals(
        System.Text.Encoding.UTF8.GetBytes(provided),
        System.Text.Encoding.UTF8.GetBytes(expected));
```
From [`RoomRegistry.cs` lines 117-122](../../src/Tradeground.Api/Rooms/RoomRegistry.cs#L117-L122).

**Why not just `provided == expected`?** A normal string comparison stops at the **first different
character**. So a guess with the right first character takes a tiny bit longer to reject than one with a
wrong first character. An attacker who measures millions of responses can, in principle, find the key
one character at a time. That's a **timing attack**.

`FixedTimeEquals` always compares **every byte**, so the time doesn't depend on how much matched.

Like a combination lock that only tells you "wrong" after you've tried all the digits, never "the first
digit was right".

Player keys work slightly differently: the key is the player's id, so the room looks it up in its
players dictionary (`r.IsPlayer(traderKey)`) rather than comparing strings one by one. Host keys, which
are compared directly against one stored value, use `Matches`.

### D4. Room codes are short, so they're not secrets

```csharp
// No 0/O or 1/I/L, so codes are easy to read aloud in a classroom.
private const string CodeAlphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
private const int CodeLength = 6;
```
From [`RoomRegistry.cs` lines 30-32](../../src/Tradeground.Api/Rooms/RoomRegistry.cs#L30-L32).

A 6-character code is easy to share but **not** a secret: it only lets you see a room or join it. Doing
things in a room needs the 128-bit key.

---

## Part E: The actor model

### E1. The problem: many threads, one room

A classroom of 30 students all click "Buy" in the same second. ASP.NET Core handles each request on a
thread from a **thread pool**, so 30 requests can be running **at the same time**, on different CPU
cores, all wanting the same `GameRoom`.

But `GameRoom` and `OrderBook` are **not thread-safe** (on purpose, lesson 03). If two threads change
the same dictionary at once, it can be corrupted. Two buys could both pass the risk check before either
is booked. A trade could be half-applied when another thread reads the ledger.

This is the classic **race condition**.

### E2. Two possible fixes

**Option 1: a lock.** Wrap every room method in `lock (room) { ... }`. Only one thread inside at a time.
It works, but every waiting thread is **blocked** (sitting idle, holding a thread pool thread), lock
code spreads everywhere, and it's easy to forget one.

**Option 2: an actor.** Give each room **one mailbox and one worker**. Requests don't touch the room;
they drop a note in the mailbox and wait for a reply. The single worker takes notes out **one at a
time** and runs them. Only the worker ever touches the room.

Analogy: a busy café with one barista. Customers don't walk behind the counter and make their own coffee
(chaos). They put their order in a queue; the barista makes one at a time, in order, and calls out each
name when it's ready.

Tradeground uses actors for multiplayer rooms. (For a **solo** Up or Down run, a simple lock is enough,
because only one person uses it: see the comment in
[`ChartRunStore.cs` lines 10-14](../../src/Tradeground.Api/Charts/ChartRunStore.cs#L10-L14).)

### E3. The picture

```
   HTTP request A ---\                                       +------------------+
   HTTP request B ----+--> TryWrite(work) -->  MAILBOX  -->  |  ONE worker loop |---> GameRoom / HistoryRoom
   HTTP request C ---/      (any thread)     [ w1 w2 w3 ]    |  runs w1, w2, w3 |     (only this thread
   History ticker  -/                         bounded:1000   |  one at a time   |      ever touches it)
                                                             +--------+---------+
                                                                      |
   request A awaits its Task <------- SetResult(answer) --------------+
   request B awaits its Task <------- SetResult(answer) --------------+

   Mailbox full?  TryWrite returns false  ->  RoomBusyException  ->  middleware  ->  HTTP 503 + Retry-After: 1
```

### E4. The real code, a few lines at a time

```csharp
public class Actor<TRoom> : IAsyncDisposable
    where TRoom : class
{
    private const int MailboxCapacity = 1_000;

    private readonly TRoom _room;
    private readonly Channel<Action> _mailbox;
    private readonly Task _worker;
```
From [`RoomActor.cs` lines 21-28](../../src/Tradeground.Api/Rooms/RoomActor.cs#L21-L28).

- Generic over the room type, so Market Maker and Trade Through History share this exact code (lesson 02).
- The mailbox is a `Channel<Action>`: a thread-safe queue of "things to do". An `Action` is a function
  that takes nothing and returns nothing.
- `_worker` is the background loop.

**The constructor creates the mailbox and starts the worker:**

```csharp
public Actor(TRoom room)
{
    _room = room;
    _mailbox = Channel.CreateBounded<Action>(new BoundedChannelOptions(MailboxCapacity)
    {
        SingleReader = true,
        SingleWriter = false,
        FullMode = BoundedChannelFullMode.Wait,
    });
    _worker = Task.Run(RunAsync);
}
```
From [`RoomActor.cs` lines 30-40](../../src/Tradeground.Api/Rooms/RoomActor.cs#L30-L40).

- **Bounded** to 1,000 items: the queue can't grow forever.
- `SingleReader = true`: only the worker reads (lets the channel use a faster implementation).
- `SingleWriter = false`: many requests write at once.
- `Task.Run(RunAsync)` starts the worker loop on the thread pool.

**The worker loop:**

```csharp
private async Task RunAsync()
{
    await foreach (var item in _mailbox.Reader.ReadAllAsync().ConfigureAwait(false))
    {
        item();
    }
}
```
From [`RoomActor.cs` lines 74-80](../../src/Tradeground.Api/Rooms/RoomActor.cs#L74-L80).

Wait for the next item, run it, repeat. When the mailbox is empty, `await` means the loop **isn't using
a thread at all**; it wakes up when something arrives. Each item runs to completion before the next
starts, so the room sees **one operation at a time**, in a strict order. No locks.

**`Ask`: how a request sends work and gets an answer back:**

```csharp
public Task<T> Ask<T>(Func<TRoom, T> work)
{
    var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);

    void Run()
    {
        try
        {
            completion.SetResult(work(_room));
        }
        catch (Exception ex)
        {
            completion.SetException(ex);
        }
    }

    if (!_mailbox.Writer.TryWrite(Run))
    {
        completion.SetException(new RoomBusyException());
    }

    return completion.Task;
}
```
From [`RoomActor.cs` lines 43-65](../../src/Tradeground.Api/Rooms/RoomActor.cs#L43-L65).

Step by step:

1. Make a `TaskCompletionSource<T>`: a Task you complete by hand later (like `new Promise` with its
   `resolve` and `reject`).
2. Wrap the caller's work in a small local function `Run`. When the **worker** runs it, it calls
   `work(_room)` and puts the answer into the Task (`SetResult`), or the exception (`SetException`). An
   exception in one request's work doesn't kill the worker loop.
3. `TryWrite(Run)` drops it in the mailbox. If the mailbox is **full**, `TryWrite` returns `false`
   **immediately** (it never waits), and the Task fails with `RoomBusyException`.
4. Return the Task. The endpoint `await`s it.

`RunContinuationsAsynchronously` is subtle but important: without it, when the worker calls
`SetResult`, the waiting endpoint's code could continue **on the worker's thread**, holding up the
room's next item while it, say, sends SignalR messages. With it, the endpoint continues elsewhere and the
worker moves straight on.

### E5. Backpressure: saying "not now" instead of falling over

What if a flood of requests arrives faster than the worker can handle? Without a limit, the queue would
grow until the server runs out of memory, and every request would get slower and slower.

**Backpressure** means pushing back on the sender. Here: the mailbox holds at most 1,000 items; beyond
that, new requests fail fast with `RoomBusyException`, which the middleware turns into:

```
HTTP/1.1 503 Service Unavailable
Retry-After: 1
```

The browser's error message for 503 is "The server is busy. Try again in a moment."
([`TradegroundApi.cs` line 189](../../src/Tradeground.Web/Services/TradegroundApi.cs#L189)). Players can
retry; the server stays healthy. (The history clock retries by itself, lesson 05.)

### E6. Why "one work item" matters: check-then-act

Look at joining a Market Maker room:

```csharp
// The name is picked INSIDE the room's worker, so checking "is it taken?" and joining
// happen as one step. Two players joining at the same moment can't both get the same name.
var joined = await room.Ask(r =>
{
    ...
    string name;
    do
    {
        name = NameGenerator.Next();
    }
    while (r.IsNameTaken(name));

    var joinedPlayer = r.Join(traderKey, name);
    return new JoinOutcome(joinedPlayer, null, r.Players.Count);
});
```
From [`RoomEndpoints.cs` lines 103-126](../../src/Tradeground.Api/Endpoints/RoomEndpoints.cs#L103-L126).

If the endpoint did `await room.Ask(r => r.IsNameTaken(name))` and then, separately,
`await room.Ask(r => r.Join(...))`, another join could slip in **between** the two. Both players would
see "Swift Otter 42 is free" and both take it. That's a **check-then-act race**. Doing both in **one**
work item makes them atomic. A test fires 40 joins at once and checks all 40 names are different
([`RoomApiTests.cs` lines 178-187](../../tests/Tradeground.Api.Tests/RoomApiTests.cs#L178-L187)).

The same reasoning is why `PlaceOrder` takes the snapshot inside the same `Ask` as the order: the pushed
book is exactly the state right after that order.

### E7. One room per actor, rooms in a concurrent dictionary

```csharp
public sealed class RoomRegistry(TimeProvider time)
{
    private readonly ConcurrentDictionary<string, RoomActor> _rooms = new(StringComparer.OrdinalIgnoreCase);

    public RoomActor Create(GameMode mode, ulong seed)
    {
        while (true)
        {
            var code = RandomNumberGenerator.GetString(CodeAlphabet, CodeLength);
            var actor = new RoomActor(code, Secrets.NewToken(), new GameRoom(mode, seed), time.GetUtcNow());
            if (_rooms.TryAdd(code, actor))
            {
                return actor;
            }

            // Extremely rare code collision: throw this actor away and try another code.
            _ = actor.DisposeAsync().AsTask();
        }
    }
```
From [`RoomRegistry.cs` lines 9-31](../../src/Tradeground.Api/Rooms/RoomRegistry.cs#L9-L31).

Many rooms run **in parallel** (each has its own worker), but each room is strictly sequential. The
registry itself is shared by all requests, so it's a `ConcurrentDictionary`. `TryAdd` is atomic: if two
rooms got the same random code at the same instant, only one wins and the other tries a new code.

Rooms live **in memory**. That's why the app runs as a single server (lesson 12): a second copy wouldn't
see the first one's rooms.

---

## Your turn

### Exercise 1: Play Market Maker with curl

Start the app (`dotnet run --project src/Tradeground.Api`) and, in a Git Bash terminal:

```bash
# 1. Create a room (note the code and hostKey in the reply, and the 201 status)
curl -i -X POST http://localhost:5080/api/rooms -H "Content-Type: application/json" -d '{"modeId":"trader-dice"}'

# 2. Join twice (note each traderKey and privateClue)
curl -s -X POST http://localhost:5080/api/rooms/CODE/players
curl -s -X POST http://localhost:5080/api/rooms/CODE/players

# 3. Player 1 sells 5 at 30; player 2 buys 5 at market
curl -s -X POST http://localhost:5080/api/rooms/CODE/orders -H "X-Trader-Key: KEY1" -H "Content-Type: application/json" -d '{"side":"Sell","type":"Limit","quantity":5,"limitPrice":30}'
curl -s -X POST http://localhost:5080/api/rooms/CODE/orders -H "X-Trader-Key: KEY2" -H "Content-Type: application/json" -d '{"side":"Buy","type":"Market","quantity":5}'

# 4. Settle as the host
curl -s -X POST http://localhost:5080/api/rooms/CODE/settlement -H "X-Host-Key: HOSTKEY"
```

Then try the failure cases and predict the status code **before** running each: a wrong trader key, a
player's key used as the host key, an unknown room code, and an order for 1,000 contracts.

<details><summary>Hint</summary>

Wrong trader key: 401. Player key as host key: 401. Unknown room: 404. 1,000 contracts: **200** with
`"status":"Rejected"` and a "Position limit" reason: the room's pre-trade risk check (worst case 1,000 >
50) rejects it before it even reaches the engine. A rejected order is a business outcome, not a malformed
request. Check the settlement: the two P&L values add up to
zero.
</details>

### Exercise 2: Write an integration test: you can't cancel someone else's order

In [`RoomApiTests.cs`](../../tests/Tradeground.Api.Tests/RoomApiTests.cs), add a test: Alice places a
resting limit buy; Bob tries to `DELETE` it with his own key. Expect **404**, and Alice's order should
still be there (check `/me` for Alice).

<details><summary>Hint</summary>

Copy `A_player_can_see_and_cancel_their_resting_orders` and change the key on the `DELETE` to
`bob.TraderKey`. Why 404 and not 403? The engine's `Cancel` returns `false` both for "no such order" and
"not yours", and the endpoint maps `false` to `Results.NotFound()`, so it doesn't reveal whether an order
id exists.
</details>

### Exercise 3: Prove backpressure with a unit test

Add a test to `tests/Tradeground.Api.Tests` that fills an actor's mailbox:

1. Create `new Actor<object>(new object())`.
2. Send one work item that **blocks** until you release it (use a `ManualResetEventSlim`), and wait
   until it has started, so the worker is busy.
3. Send 1,000 more items: they all fit in the mailbox.
4. The next `Ask` should fail with `RoomBusyException`.
5. Release the blocker, and `await actor.DisposeAsync()`.

<details><summary>Hint</summary>

```csharp
[Fact]
public async Task A_full_mailbox_fails_fast_with_RoomBusyException()
{
    var actor = new Actor<object>(new object());
    using var started = new ManualResetEventSlim();
    using var release = new ManualResetEventSlim();

    var blocker = actor.Ask(_ => { started.Set(); release.Wait(); return 0; });
    started.Wait();

    var queued = Enumerable.Range(0, 1_000).Select(i => actor.Ask(room => i)).ToList();
    await Should.ThrowAsync<RoomBusyException>(() => actor.Ask(_ => 0));

    release.Set();
    await blocker;
    await Task.WhenAll(queued);
    await actor.DisposeAsync();
}
```

You'll need `using Tradeground.Api.Rooms;`. Why does the blocker have to *start* first? Because until the
worker takes it out of the mailbox, it occupies one of the 1,000 slots.
</details>

---

## Check yourself

1. What are the four parts of an HTTP request?
2. Why does Tradeground return 200 for a rejected order instead of 400?
3. Why is the host key compared with `FixedTimeEquals` instead of `==`?
4. In the actor, what happens when the mailbox already has 1,000 items?
5. Why must "is this name taken?" and "join" happen in one `Ask`?

<details><summary>Answers</summary>

1. Method, path, headers, body.
2. The request was well formed; the answer is just "no" (like an exchange reject). 400 is for malformed
   requests.
3. `==` stops at the first different character, so response time leaks how much of a guess matched;
   `FixedTimeEquals` always compares every byte.
4. `TryWrite` returns false immediately, the Task fails with `RoomBusyException`, and the middleware turns
   it into 503 with `Retry-After: 1`.
5. Otherwise another join could run between the check and the join, and two players could get the same
   name (a check-then-act race). One work item runs atomically on the room's single worker.
</details>

---

## Interview questions

**"How does your server handle many players hitting the same room at once?"**

> "Each room is an actor: one bounded channel as a mailbox and one worker loop. Requests don't touch the
> room; they post a function into the mailbox and await a TaskCompletionSource that the worker completes.
> The worker runs items one at a time, so the game logic needs no locks and every room processes orders
> in a strict sequence. Different rooms run in parallel. The actor is generic, `Actor<TRoom>`, so both
> multiplayer games share the same tested concurrency code."

**"What's backpressure and how did you implement it?"**

> "It's pushing back on producers when a consumer can't keep up, instead of buffering forever. Each
> room's mailbox holds at most 1,000 items. If it's full, `TryWrite` fails immediately and the request
> gets a `RoomBusyException`, which one middleware turns into a 503 with `Retry-After: 1`. Memory stays
> bounded and the server degrades gracefully. The game clock catches that exception and retries after 50
> milliseconds, because it must never drop a candle."

**"How do guests authenticate without accounts?"**

> "When you join, the server generates a 128-bit key with the cryptographic RNG and you send it back in a
> header like `X-Trader-Key`. Headers rather than the URL, because URLs leak into history, logs and the
> Referer header. Host keys are compared in constant time with `CryptographicOperations.FixedTimeEquals`
> so response timing can't reveal how much of a guess matched. The key is also the trader id inside the
> game, so the API maps trades to public contracts that drop trader ids before anything is broadcast."

**"Why minimal APIs instead of controllers?"**

> "The endpoints are thin: translate HTTP to a room call and back. Minimal APIs keep that small. Each
> feature has a static class with one `Map...Endpoints` extension method, so `Program.cs` stays readable,
> and parameters are bound by convention: route values, the JSON body, and services from DI."

**"What status codes does your API use and why?"**

> "201 with a Location for created rooms, 200 for reads and order results, 204 for cancels, 400 with
> ProblemDetails for invalid input like an unknown mode, 401 for a missing or wrong key, 404 for unknown
> rooms or orders, 409 for valid requests that conflict with state, like joining a round that's over or revealing
> a clue when there are none left, and 503 with Retry-After when a room's mailbox is full. Order rejections
> are 200 with a status and reason, because they're business outcomes, not client errors."

---

## Words to know

| Word | Meaning |
|---|---|
| **HTTP method** | The verb: GET (read), POST (create or act), DELETE (remove). |
| **Status code** | A number summarising the result: 2xx ok, 4xx caller's fault, 5xx server's. |
| **Header** | Extra information on a request or response (`X-Trader-Key`, `Retry-After`). |
| **REST** | Style where URLs name resources and methods say what to do with them. |
| **Middleware** | A step every request passes through, in order. |
| **Minimal API** | ASP.NET Core endpoints written as `MapGet`/`MapPost` plus functions. |
| **Binding** | Filling endpoint parameters from the route, body, headers and DI. |
| **Bearer key** | A secret that grants access to whoever presents it. |
| **Timing attack** | Learning a secret by measuring how long comparisons take. |
| **Constant-time comparison** | A comparison whose duration doesn't depend on the data. |
| **Thread pool** | A set of threads .NET reuses to run requests and tasks. |
| **Race condition** | A bug where the result depends on the timing of two threads. |
| **Actor** | An object with a private mailbox, processed one message at a time. |
| **Channel** | .NET's thread-safe producer/consumer queue. |
| **Backpressure** | Refusing or slowing new work when the consumer is full. |
| **TaskCompletionSource** | A Task you complete by hand, like a Promise's resolve/reject. |
| **Atomic** | Happens as one indivisible step; nothing can run in the middle. |

---

Previous: [Lesson 05: Trade Through History](05-trade-through-history.md) | Next: [Lesson 07: SignalR and real time](07-signalr-realtime.md)
