using System.Security.Claims;
using Microsoft.AspNetCore.SignalR;
using Tradeground.Api.Endpoints;
using Tradeground.Api.Hubs;
using Tradeground.Api.Rooms;
using Tradeground.Api.Security;
using Tradeground.Contracts;
using Tradeground.Engine;
using Tradeground.Game.History;
using GamePhase = Tradeground.Game.History.HistoryPhase;

namespace Tradeground.Api.History;

/// <summary>
/// Trade Through History over REST. Players send the key they got when creating or joining as
/// X-History-Key; the host also has X-History-Host-Key, which starts a friends game. Both are random
/// 128-bit secrets. Live updates (candles, trades, the finish) come over SignalR.
/// </summary>
public static class HistoryEndpoints
{
    /// <summary>A friends game is for a small group; the cap also stops one room growing without limit.</summary>
    public const int MaxPlayersPerRoom = 8;

    public const int MaxNameLength = 20;

    public static readonly IReadOnlyList<int> Minutes = [2, 4, 6];

    /// <summary>10,000, 100,000 or 1,000,000 credits, in cents.</summary>
    public static readonly IReadOnlyList<long> StartingCash = [1_000_000, 10_000_000, 100_000_000];

    public static IEndpointRouteBuilder MapHistoryEndpoints(this IEndpointRouteBuilder app)
    {
        var history = app.MapGroup("/api/history");
        history.MapGet("/options", () => new HistoryOptions(
            Minutes,
            StartingCash,
            ComputerTrader.Roster.Select(b => new HistoryBotView(b.Name, b.Style)).ToList(),
            MaxPlayersPerRoom));

        // Rate limits per client address (Security/RateLimits.cs): opening a game or taking a seat uses
        // the "new game" allowance, anything done inside a game the "trading" one.
        var rooms = history.MapGroup("/rooms")
            // Lookups by code that find nothing are counted, so codes can't be guessed (Security/CodeGuessLimiter.cs).
            .AddEndpointFilter<RoomLookupFilter>();
        rooms.MapPost("/", Create).RequireRateLimiting(RateLimits.NewGamePolicy);
        rooms.MapGet("/{code}", GetRoom);
        rooms.MapPost("/{code}/players", Join).RequireRateLimiting(RateLimits.NewGamePolicy);
        rooms.MapPost("/{code}/start", Start).RequireRateLimiting(RateLimits.TradingPolicy);
        rooms.MapGet("/{code}/me", GetMe);
        rooms.MapPost("/{code}/orders", PlaceOrder).RequireRateLimiting(RateLimits.TradingPolicy);
        rooms.MapDelete("/{code}/orders/{orderId:long}", CancelOrder).RequireRateLimiting(RateLimits.TradingPolicy);
        rooms.MapPost("/{code}/stops", AddStop).RequireRateLimiting(RateLimits.TradingPolicy);
        rooms.MapDelete("/{code}/stops/{stopId:long}", CancelStop).RequireRateLimiting(RateLimits.TradingPolicy);
        return app;
    }

    private static async Task<IResult> Create(
        CreateHistoryRequest request,
        HttpContext http,
        HistoryRoomRegistry registry,
        HistoryTicker ticker,
        TimeProvider time)
    {
        var problems = new Dictionary<string, string[]>();
        if (!Enum.IsDefined(request.Mode))
        {
            problems[nameof(request.Mode)] = ["Choose solo, against computer traders, or with friends."];
        }

        if (!Minutes.Contains(request.Minutes))
        {
            problems[nameof(request.Minutes)] = [$"Choose a time limit of {string.Join(", ", Minutes)} minutes."];
        }

        if (!StartingCash.Contains(request.StartingCash))
        {
            problems[nameof(request.StartingCash)] = ["Choose 10,000, 100,000 or 1,000,000 credits."];
        }

        if (NameProblem(request.Name) is { } nameProblem)
        {
            problems[nameof(request.Name)] = [nameProblem];
        }

        if (problems.Count > 0)
        {
            return Results.ValidationProblem(problems);
        }

        var owner = ClientAddress.KeyFor(http);
        if (registry.Create(request.Mode, request.Minutes, request.StartingCash, (ulong)Random.Shared.NextInt64(), owner, out var status) is not { } room)
        {
            return RoomCapacity.Refused(status, http);
        }

        // Solo is always alone; "against computer traders" always has them; friends choose.
        var bots = request.Mode switch
        {
            HistoryMode.Solo => false,
            HistoryMode.Bots => true,
            _ => request.Bots,
        };

        var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
        var name = await room.Ask(r =>
        {
            var seat = r.Join(room.HostPlayerKey, PickName(r, request.Name), userId);
            if (bots)
            {
                r.AddBots();
            }

            // Solo and bot games have nobody to wait for, so they start straight away.
            if (room.Mode != HistoryMode.Friends)
            {
                r.Start();
                room.MarkStarted(time.GetUtcNow());
            }

            return seat.Name;
        });

        if (room.StartedAt is not null)
        {
            ticker.Start(room);
        }

        return Results.Created($"/api/history/rooms/{room.Code}", new HistorySeatView(room.Code, room.HostPlayerKey, room.HostKey, name));
    }

    private static async Task<IResult> GetRoom(string code, HistoryRoomRegistry registry, TimeProvider time) =>
        registry.TryGet(code, out var room)
            ? Results.Ok(await room.Ask(r => r.ToView(room, time.GetUtcNow())))
            : Results.NotFound();

    private static async Task<IResult> Join(
        string code,
        JoinHistoryRequest request,
        HttpContext http,
        HistoryRoomRegistry registry,
        IHubContext<MarketHub> hub,
        TimeProvider time)
    {
        if (!registry.TryGet(code, out var room))
        {
            return Results.NotFound();
        }

        if (NameProblem(request.Name) is { } nameProblem)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { [nameof(request.Name)] = [nameProblem] });
        }

        var key = Secrets.NewToken();
        var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);

        // Checking and joining happen in one work item, so two people can't both take the last seat
        // or the same name.
        var outcome = await room.Ask(r =>
        {
            if (room.Mode != HistoryMode.Friends)
            {
                return new JoinOutcome(null, "This is a private game.", null);
            }

            if (r.Phase != GamePhase.Lobby)
            {
                return new JoinOutcome(null, "This game has already started. Ask your host for a new room.", null);
            }

            if (r.People.Count() >= MaxPlayersPerRoom)
            {
                return new JoinOutcome(null, $"This room is full: {MaxPlayersPerRoom} players at most.", null);
            }

            if (!string.IsNullOrWhiteSpace(request.Name) && r.IsNameTaken(request.Name))
            {
                return new JoinOutcome(null, $"Someone in this room is already called {request.Name.Trim()}. Pick another name.", null);
            }

            var seat = r.Join(key, PickName(r, request.Name), userId);
            return new JoinOutcome(seat.Name, null, r.ToView(room, time.GetUtcNow()));
        });

        if (outcome.Name is null)
        {
            return Results.Conflict(outcome.Error);
        }

        await hub.Clients.Group(HistoryTicker.GroupFor(room.Code)).SendAsync(HistoryEvents.RoomChanged, outcome.View);
        return Results.Ok(new HistorySeatView(room.Code, key, null, outcome.Name));
    }

    private static async Task<IResult> Start(
        string code,
        HttpRequest http,
        HistoryRoomRegistry registry,
        HistoryTicker ticker,
        IHubContext<MarketHub> hub,
        TimeProvider time)
    {
        if (!registry.TryGet(code, out var room))
        {
            return Results.NotFound();
        }

        if (!Secrets.Matches(http.Headers[ApiHeaders.HistoryHostKey].ToString(), room.HostKey))
        {
            return Results.Unauthorized();
        }

        var view = await room.Ask(r =>
        {
            if (r.Phase != GamePhase.Lobby)
            {
                return null;
            }

            r.Start();
            var now = time.GetUtcNow();
            room.MarkStarted(now);
            return r.ToView(room, now);
        });

        if (view is null)
        {
            return Results.Conflict("The game has already started.");
        }

        ticker.Start(room);
        await hub.Clients.Group(HistoryTicker.GroupFor(room.Code)).SendAsync(HistoryEvents.RoomChanged, view);
        return Results.Ok(view);
    }

    private static async Task<IResult> GetMe(string code, HttpRequest http, HistoryRoomRegistry registry)
    {
        if (!registry.TryGet(code, out var room))
        {
            return Results.NotFound();
        }

        var key = KeyOf(http);
        var me = await room.Ask(r => r.IsPerson(key) ? r.ToMe(room, key) : null);
        return me is null ? Results.Unauthorized() : Results.Ok(me);
    }

    private static async Task<IResult> PlaceOrder(
        string code,
        PlaceOrderRequest request,
        HttpRequest http,
        HistoryRoomRegistry registry,
        IHubContext<MarketHub> hub)
    {
        if (!registry.TryGet(code, out var room))
        {
            return Results.NotFound();
        }

        if (!Enum.IsDefined(request.Side) || !Enum.IsDefined(request.Type))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Order"] = ["Choose buy or sell, and market or limit."] });
        }

        var key = KeyOf(http);
        var order = new OrderRequest(key, request.Side, request.Type, request.Quantity, request.Type == OrderType.Limit ? request.LimitPrice : null);

        // Risk check, matching and the snapshot in ONE work item: the snapshot is exactly the state
        // right after this order, and no candle can arrive in between.
        var outcome = await room.Ask(r => r.IsPerson(key)
            ? (Result: r.Submit(order), Snapshot: r.Snapshot())
            : default((OrderResult Result, BookSnapshot Snapshot)?));

        if (outcome is not { } o)
        {
            return Results.Unauthorized();
        }

        if (o.Result.Status != OrderStatus.Rejected)
        {
            var group = hub.Clients.Group(HistoryTicker.GroupFor(room.Code));
            await group.SendAsync(HistoryEvents.BookUpdated, o.Snapshot);
            if (o.Result.Trades.Count > 0)
            {
                await group.SendAsync(HistoryEvents.TradesExecuted, o.Result.Trades.Select(t => t.ToPublic()).ToList());
            }
        }

        // A rejected order is a normal outcome (like an exchange's reject message): 200 with the reason.
        return Results.Ok(o.Result.ToResponse());
    }

    private static async Task<IResult> CancelOrder(
        string code,
        long orderId,
        HttpRequest http,
        HistoryRoomRegistry registry,
        IHubContext<MarketHub> hub)
    {
        if (!registry.TryGet(code, out var room))
        {
            return Results.NotFound();
        }

        var key = KeyOf(http);
        var outcome = await room.Ask(r => r.IsPerson(key)
            ? (Cancelled: r.Cancel(key, orderId), Snapshot: r.Snapshot())
            : default((bool Cancelled, BookSnapshot Snapshot)?));

        if (outcome is not { } o)
        {
            return Results.Unauthorized();
        }

        if (!o.Cancelled)
        {
            return Results.NotFound();
        }

        await hub.Clients.Group(HistoryTicker.GroupFor(room.Code)).SendAsync(HistoryEvents.BookUpdated, o.Snapshot);
        return Results.NoContent();
    }

    private static async Task<IResult> AddStop(string code, HistoryStopRequest request, HttpRequest http, HistoryRoomRegistry registry)
    {
        if (!registry.TryGet(code, out var room))
        {
            return Results.NotFound();
        }

        var key = KeyOf(http);
        var result = await room.Ask(r => r.IsPerson(key) ? r.AddStop(key, request.Quantity, request.StopPrice) : null);
        return result is null
            ? Results.Unauthorized()
            : Results.Ok(new HistoryStopResponse(result.Stop is { } stop ? HistoryMapping.ToView(stop) : null, result.RejectReason));
    }

    private static async Task<IResult> CancelStop(string code, long stopId, HttpRequest http, HistoryRoomRegistry registry)
    {
        if (!registry.TryGet(code, out var room))
        {
            return Results.NotFound();
        }

        var key = KeyOf(http);
        var cancelled = await room.Ask(r => r.IsPerson(key) ? r.CancelStop(key, stopId) : (bool?)null);
        return cancelled switch
        {
            null => Results.Unauthorized(),
            false => Results.NotFound(),
            true => Results.NoContent(),
        };
    }

    private static string KeyOf(HttpRequest http) => http.Headers[ApiHeaders.HistoryKey].ToString();

    /// <summary>
    /// Names are optional and short, and only use letters, digits, spaces and a little punctuation:
    /// they are shown to everyone in the room, so nothing that could break the page or fill the screen.
    /// </summary>
    private static string? NameProblem(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var trimmed = name.Trim();
        if (trimmed.Length > MaxNameLength)
        {
            return $"Keep your name to {MaxNameLength} characters or fewer.";
        }

        if (!trimmed.All(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '\'' or '.' or '_'))
        {
            return "Use only letters, numbers, spaces, and - ' . _ in your name.";
        }

        return ComputerTrader.Roster.Any(b => string.Equals(b.Name, trimmed, StringComparison.OrdinalIgnoreCase))
            ? "That's one of the computer traders' names. Pick another."
            : null;
    }

    /// <summary>The name asked for, or a made-up one (like Market Maker's) that nobody in the room has.</summary>
    private static string PickName(HistoryRoom room, string? requested)
    {
        if (!string.IsNullOrWhiteSpace(requested))
        {
            return requested.Trim();
        }

        string name;
        do
        {
            name = NameGenerator.Next();
        }
        while (room.IsNameTaken(name));

        return name;
    }

    private sealed record JoinOutcome(string? Name, string? Error, HistoryRoomView? View);
}
