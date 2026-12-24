using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Tradeground.Api.History;
using Tradeground.Api.Records;
using Tradeground.Contracts;
using Tradeground.Engine;
using Tradeground.Game.History;
using HistoryPhase = Tradeground.Contracts.HistoryPhase;

namespace Tradeground.Api.Tests;

/// <summary>
/// The real app with a fake clock (so a timed game plays in milliseconds), a fake results store (to
/// see what gets saved) and a test-only way to be "signed in": an X-Test-User header.
/// </summary>
public sealed class HistoryAppFactory : WebApplicationFactory<Program>
{
    public const string TestUserHeader = "X-Test-User";

    public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));

    public RecordingGameRecords Records { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureServices(services =>
        {
            services.AddSingleton<TimeProvider>(Clock);
            services.AddSingleton<IGameRecords>(Records);
            services.AddSingleton<IStartupFilter, TestSignIn>();
        });
    }

    /// <summary>Stands in for the accounts system: the header becomes the signed-in user's id.</summary>
    private sealed class TestSignIn : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, nextMiddleware) =>
            {
                if (context.Request.Headers[TestUserHeader].ToString() is { Length: > 0 } user)
                {
                    context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, user)], "Test"));
                }

                await nextMiddleware(context);
            });
            next(app);
        };
    }
}

public sealed class RecordingGameRecords : IGameRecords
{
    public ConcurrentQueue<(string UserId, HistoryResultRecord Result)> History { get; } = new();

    public Task RecordChartCallAsync(string userId, ChartCallRecord call, CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task RecordHistoryResultAsync(string userId, HistoryResultRecord result, CancellationToken cancellationToken = default)
    {
        History.Enqueue((userId, result));
        return Task.CompletedTask;
    }
}

public sealed class HistoryApiTests(HistoryAppFactory factory) : IClassFixture<HistoryAppFactory>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    [Fact]
    public async Task Options_list_the_time_limits_starting_money_and_computer_traders()
    {
        using var client = factory.CreateClient();

        var options = await client.GetFromJsonAsync<HistoryOptions>("/api/history/options", Json);

        options.ShouldNotBeNull().Minutes.ShouldBe([2, 4, 6]);
        options.StartingCash.ShouldBe([1_000_000L, 10_000_000L, 100_000_000L]);
        options.Bots.Select(b => b.Name).ShouldContain("Holly Holder");
    }

    [Fact]
    public async Task A_solo_game_starts_at_once_plays_to_the_end_and_reveals_the_market()
    {
        using var client = factory.CreateClient();
        var seat = await CreateAsync(client, HistoryMode.Solo, userId: "user-42");

        var start = await GetRoomAsync(client, seat.Code);
        start.Phase.ShouldBe(HistoryPhase.Running);
        start.Price.ShouldBe(10_000, "every game starts at an index of 100.00");
        start.Book.Asks.ShouldNotBeEmpty("the house is already quoting");
        start.Standings.ShouldHaveSingleItem().IsBot.ShouldBeFalse("solo means no computer traders");

        var buy = await SendAsync<PlaceOrderResponse>(client, HttpMethod.Post, $"/api/history/rooms/{seat.Code}/orders",
            new PlaceOrderRequest(Side.Buy, OrderType.Market, 10, null), seat.PlayerKey);
        buy.Status.ShouldBe(OrderStatus.Filled);

        factory.Clock.Advance(TimeSpan.FromMinutes(2));
        var end = await WaitForAsync(client, seat.Code, r => r.Phase == HistoryPhase.Finished);

        end.Played.ShouldBe(end.PlayCandles);
        end.Candles.Count.ShouldBe(end.WarmupCandles + end.PlayCandles);
        end.MillisecondsLeft.ShouldBe(0);
        var results = end.Results.ShouldNotBeNull();
        var me = results.Ranking.ShouldHaveSingleItem();
        me.Units.ShouldBe(10);
        me.Value.ShouldBe(me.Cash + (10 * results.EndPrice));
        results.BuyAndHoldValue.ShouldBe(100 * results.EndPrice, "10,000 credits buys exactly 100 units at 100.00");
        results.Reveal.Title.ShouldNotBeNullOrWhiteSpace();
        results.Reveal.Market.ShouldNotBeNullOrWhiteSpace();
        results.Reveal.To.ShouldBeGreaterThan(results.Reveal.From);

        var saved = await WaitForValueAsync(() => factory.Records.History.FirstOrDefault(h => h.UserId == "user-42"));
        saved.Result.FinalValue.ShouldBe(me.Value);
        saved.Result.Mode.ShouldBe("Solo");
        saved.Result.Rank.ShouldBe(1);
    }

    [Fact]
    public async Task Candles_arrive_on_the_clock_and_the_future_is_never_sent_early()
    {
        using var client = factory.CreateClient();
        var seat = await CreateAsync(client, HistoryMode.Bots, minutes: 6);
        var scenario = await ScenarioOfAsync(seat.Code);
        var expected = scenario.Candles.Select(c => PriceIndex.Rebase(c, scenario.StartPrice)).ToList();

        var first = await GetRoomAsync(client, seat.Code);
        first.Played.ShouldBe(0);
        first.Candles.Count.ShouldBe(scenario.WarmupCandles, "only the warm-up before the first candle");

        var interval = TimeSpan.FromMinutes(6) / scenario.PlayCandles;
        factory.Clock.Advance(interval * 3);
        var later = await WaitForAsync(client, seat.Code, r => r.Played >= 3);

        later.Played.ShouldBe(3);
        later.Candles.Count.ShouldBe(scenario.WarmupCandles + 3);
        later.Candles[^1].Close.ShouldBe(expected[scenario.WarmupCandles + 2].Close);
        later.Price.ShouldBe(expected[scenario.WarmupCandles + 2].Close);
        var expectedLeft = (long)(TimeSpan.FromMinutes(6) - (interval * 3)).TotalMilliseconds;
        Math.Abs(later.MillisecondsLeft - expectedLeft).ShouldBeLessThanOrEqualTo(1L);
    }

    [Fact]
    public async Task Nothing_identifies_the_market_until_the_game_is_over()
    {
        using var client = factory.CreateClient();
        var seat = await CreateAsync(client, HistoryMode.Bots);
        var scenario = await ScenarioOfAsync(seat.Code);

        var room = await client.GetStringAsync(new Uri($"/api/history/rooms/{seat.Code}", UriKind.Relative));
        using var meResponse = await SendRawAsync(client, HttpMethod.Get, $"/api/history/rooms/{seat.Code}/me", playerKey: seat.PlayerKey);
        var me = await meResponse.Content.ReadAsStringAsync();

        foreach (var secret in new[] { scenario.Title, scenario.Symbol, scenario.Name, scenario.Story, scenario.Id, "\"1d\"", "\"1w\"" })
        {
            room.ShouldNotContain(secret, Case.Insensitive);
            me.ShouldNotContain(secret, Case.Insensitive);
        }

        room.ShouldContain("\"results\":null");
    }

    [Fact]
    public async Task Unaffordable_buys_and_selling_more_than_you_own_are_rejected()
    {
        using var client = factory.CreateClient();
        var seat = await CreateAsync(client, HistoryMode.Solo);
        var orders = $"/api/history/rooms/{seat.Code}/orders";

        var tooBig = await SendAsync<PlaceOrderResponse>(client, HttpMethod.Post, orders, new PlaceOrderRequest(Side.Buy, OrderType.Limit, 1_000, 10_000), seat.PlayerKey);
        var noUnits = await SendAsync<PlaceOrderResponse>(client, HttpMethod.Post, orders, new PlaceOrderRequest(Side.Sell, OrderType.Market, 1, null), seat.PlayerKey);
        await SendAsync<PlaceOrderResponse>(client, HttpMethod.Post, orders, new PlaceOrderRequest(Side.Buy, OrderType.Market, 5, null), seat.PlayerKey);
        var tooMany = await SendAsync<PlaceOrderResponse>(client, HttpMethod.Post, orders, new PlaceOrderRequest(Side.Sell, OrderType.Market, 6, null), seat.PlayerKey);

        tooBig.Status.ShouldBe(OrderStatus.Rejected);
        tooBig.RejectReason.ShouldNotBeNull().ShouldContain("Not enough cash");
        noUnits.Status.ShouldBe(OrderStatus.Rejected);
        tooMany.Status.ShouldBe(OrderStatus.Rejected);
        tooMany.RejectReason.ShouldNotBeNull().ShouldContain("at most 5");

        var me = await SendAsync<HistoryMeView>(client, HttpMethod.Get, $"/api/history/rooms/{seat.Code}/me", playerKey: seat.PlayerKey);
        (me.Units, me.FreeUnits).ShouldBe((5L, 5L));
        me.Cash.ShouldBeGreaterThanOrEqualTo(0);
    }

    [Fact]
    public async Task A_players_own_view_carries_their_fills_and_average_price_for_the_chart()
    {
        using var client = factory.CreateClient();
        var seat = await CreateAsync(client, HistoryMode.Solo);
        var room = await GetRoomAsync(client, seat.Code);
        var bought = await SendAsync<PlaceOrderResponse>(client, HttpMethod.Post, $"/api/history/rooms/{seat.Code}/orders",
            new PlaceOrderRequest(Side.Buy, OrderType.Market, 10, null), seat.PlayerKey);

        var me = await SendAsync<HistoryMeView>(client, HttpMethod.Get, $"/api/history/rooms/{seat.Code}/me", playerKey: seat.PlayerKey);

        var fill = me.Fills.ShouldHaveSingleItem();
        (fill.Side, fill.Quantity, fill.ByStop).ShouldBe((Side.Buy, 10L, false));
        fill.Price.ShouldBe(bought.Fills.Sum(f => f.Price * f.Quantity) / 10);
        fill.Candle.ShouldBe(room.Candles.Count - 1, "a trade before the first candle is marked on the last warm-up candle, which the player can already see");
        me.AverageCost.ShouldBe(fill.Price);
    }

    [Fact]
    public async Task A_player_can_add_and_cancel_a_stop_loss_and_a_resting_order()
    {
        using var client = factory.CreateClient();
        var seat = await CreateAsync(client, HistoryMode.Solo);
        var room = $"/api/history/rooms/{seat.Code}";
        await SendAsync<PlaceOrderResponse>(client, HttpMethod.Post, $"{room}/orders", new PlaceOrderRequest(Side.Buy, OrderType.Market, 10, null), seat.PlayerKey);

        var stop = await SendAsync<HistoryStopResponse>(client, HttpMethod.Post, $"{room}/stops", new HistoryStopRequest(4, 9_000), seat.PlayerKey);
        var badStop = await SendAsync<HistoryStopResponse>(client, HttpMethod.Post, $"{room}/stops", new HistoryStopRequest(1, 20_000), seat.PlayerKey);
        var resting = await SendAsync<PlaceOrderResponse>(client, HttpMethod.Post, $"{room}/orders", new PlaceOrderRequest(Side.Buy, OrderType.Limit, 2, 5_000), seat.PlayerKey);

        var me = await SendAsync<HistoryMeView>(client, HttpMethod.Get, $"{room}/me", playerKey: seat.PlayerKey);
        me.Stops.ShouldHaveSingleItem().ShouldBe(stop.Stop.ShouldNotBeNull());
        me.FreeUnits.ShouldBe(6, "four units are set aside for the stop");
        me.Orders.ShouldHaveSingleItem().OrderId.ShouldBe(resting.OrderId);
        badStop.RejectReason.ShouldNotBeNull().ShouldContain("below the current price");

        using var cancelStop = await SendRawAsync(client, HttpMethod.Delete, $"{room}/stops/{stop.Stop!.StopId}", playerKey: seat.PlayerKey);
        using var cancelOrder = await SendRawAsync(client, HttpMethod.Delete, $"{room}/orders/{resting.OrderId}", playerKey: seat.PlayerKey);
        cancelStop.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        cancelOrder.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var after = await SendAsync<HistoryMeView>(client, HttpMethod.Get, $"{room}/me", playerKey: seat.PlayerKey);
        after.Stops.ShouldBeEmpty();
        after.Orders.ShouldBeEmpty();
    }

    [Fact]
    public async Task Friends_wait_in_a_lobby_until_the_host_starts()
    {
        using var client = factory.CreateClient();
        var host = await CreateAsync(client, HistoryMode.Friends, bots: true, name: "Host");
        var joinUrl = $"/api/history/rooms/{host.Code}/players";

        var friend = await SendAsync<HistorySeatView>(client, HttpMethod.Post, joinUrl, new JoinHistoryRequest("Sam"));
        using var sameName = await SendRawAsync(client, HttpMethod.Post, joinUrl, new JoinHistoryRequest("sam"));
        using var botName = await SendRawAsync(client, HttpMethod.Post, joinUrl, new JoinHistoryRequest("Trend Tom"));

        friend.HostKey.ShouldBeNull("only the creator gets the host key");
        sameName.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        botName.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        var lobby = await GetRoomAsync(client, host.Code);
        lobby.Phase.ShouldBe(HistoryPhase.Lobby);
        lobby.Standings.Count(s => !s.IsBot).ShouldBe(2);
        lobby.Standings.Count(s => s.IsBot).ShouldBe(ComputerTrader.Roster.Count);
        var early = await SendAsync<PlaceOrderResponse>(client, HttpMethod.Post, $"/api/history/rooms/{host.Code}/orders",
            new PlaceOrderRequest(Side.Buy, OrderType.Market, 1, null), friend.PlayerKey);
        early.RejectReason.ShouldBe("The game hasn't started yet.");

        using var notHost = await SendRawAsync(client, HttpMethod.Post, $"/api/history/rooms/{host.Code}/start", hostKey: friend.PlayerKey);
        notHost.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        var started = await SendAsync<HistoryRoomView>(client, HttpMethod.Post, $"/api/history/rooms/{host.Code}/start", hostKey: host.HostKey);
        started.Phase.ShouldBe(HistoryPhase.Running);

        using var late = await SendRawAsync(client, HttpMethod.Post, joinUrl, new JoinHistoryRequest("Latecomer"));
        late.StatusCode.ShouldBe(HttpStatusCode.Conflict);

        var hostMe = await SendAsync<HistoryMeView>(client, HttpMethod.Get, $"/api/history/rooms/{host.Code}/me", playerKey: host.PlayerKey);
        var friendMe = await SendAsync<HistoryMeView>(client, HttpMethod.Get, $"/api/history/rooms/{host.Code}/me", playerKey: friend.PlayerKey);
        (hostMe.IsHost, hostMe.Name).ShouldBe((true, "Host"));
        (friendMe.IsHost, friendMe.Name).ShouldBe((false, "Sam"));
    }

    [Fact]
    public async Task Solo_games_are_private()
    {
        using var client = factory.CreateClient();
        var seat = await CreateAsync(client, HistoryMode.Solo);

        using var join = await SendRawAsync(client, HttpMethod.Post, $"/api/history/rooms/{seat.Code}/players", new JoinHistoryRequest(null));
        using var noKey = await SendRawAsync(client, HttpMethod.Get, $"/api/history/rooms/{seat.Code}/me", playerKey: "not-a-key");

        join.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        noKey.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Bad_settings_are_rejected_with_a_reason()
    {
        using var client = factory.CreateClient();

        using var response = await SendRawAsync(client, HttpMethod.Post, "/api/history/rooms",
            new CreateHistoryRequest(HistoryMode.Solo, Minutes: 3, StartingCash: 5, Bots: false, Name: "<script>"));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var body = await response.Content.ReadAsStringAsync();
        body.ShouldContain("Minutes");
        body.ShouldContain("StartingCash");
        body.ShouldContain("Name");
    }

    [Fact]
    public async Task Subscribers_get_each_new_candle_live()
    {
        using var client = factory.CreateClient();
        var seat = await CreateAsync(client, HistoryMode.Bots);

        await using var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(factory.Server.BaseAddress, MarketEvents.HubPath.TrimStart('/')), options =>
            {
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
            })
            .AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()))
            .Build();

        var candle = new TaskCompletionSource<HistoryCandleEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.On<HistoryCandleEvent>(HistoryEvents.CandleRevealed, e => candle.TrySetResult(e));
        await connection.StartAsync();

        var initial = await connection.InvokeAsync<HistoryRoomView>(HistoryEvents.Subscribe, seat.Code);
        initial.Played.ShouldBe(0);

        factory.Clock.Advance(TimeSpan.FromMinutes(2) / initial.PlayCandles);

        var pushed = await candle.Task.WaitAsync(TimeSpan.FromSeconds(10));
        pushed.Played.ShouldBe(1);
        pushed.Price.ShouldBe(pushed.Candle.Close);
        pushed.Book.Asks.ShouldNotBeEmpty();
    }

    private async Task<HistoryScenario> ScenarioOfAsync(string code)
    {
        var registry = factory.Services.GetRequiredService<HistoryRoomRegistry>();
        registry.TryGet(code, out var room).ShouldBeTrue();
        return await room!.Ask(r => r.Scenario);
    }

    private static Task<HistorySeatView> CreateAsync(
        HttpClient client, HistoryMode mode, int minutes = 2, bool bots = false, string? name = null, string? userId = null) =>
        SendAsync<HistorySeatView>(client, HttpMethod.Post, "/api/history/rooms",
            new CreateHistoryRequest(mode, minutes, 1_000_000, bots, name), userId: userId);

    private static Task<HistoryRoomView> GetRoomAsync(HttpClient client, string code) =>
        SendAsync<HistoryRoomView>(client, HttpMethod.Get, $"/api/history/rooms/{code}");

    /// <summary>The clock is fake but the ticker runs on real threads: give it a moment to catch up.</summary>
    private static async Task<HistoryRoomView> WaitForAsync(HttpClient client, string code, Func<HistoryRoomView, bool> condition)
    {
        var view = await WaitUntilAsync(async () =>
        {
            var room = await GetRoomAsync(client, code);
            return condition(room) ? room : null;
        });
        return view;
    }

    private static Task<T> WaitForValueAsync<T>(Func<T?> check) => WaitUntilAsync(() => Task.FromResult(check()));

    private static async Task<T> WaitUntilAsync<T>(Func<Task<T?>> check)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (true)
        {
            if (await check() is { } value && !EqualityComparer<T>.Default.Equals(value, default))
            {
                return value;
            }

            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("The condition never came true.");
            }

            await Task.Delay(20);
        }
    }

    private static async Task<T> SendAsync<T>(
        HttpClient client, HttpMethod method, string url, object? body = null, string? playerKey = null, string? hostKey = null, string? userId = null)
        where T : class
    {
        using var response = await SendRawAsync(client, method, url, body, playerKey, hostKey, userId);
        response.IsSuccessStatusCode.ShouldBeTrue($"{method} {url} returned {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json)).ShouldNotBeNull();
    }

    private static async Task<HttpResponseMessage> SendRawAsync(
        HttpClient client, HttpMethod method, string url, object? body = null, string? playerKey = null, string? hostKey = null, string? userId = null)
    {
        using var request = new HttpRequestMessage(method, new Uri(url, UriKind.Relative));
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, body.GetType(), options: Json);
        }

        if (playerKey is not null)
        {
            request.Headers.Add(ApiHeaders.HistoryKey, playerKey);
        }

        if (hostKey is not null)
        {
            request.Headers.Add(ApiHeaders.HistoryHostKey, hostKey);
        }

        if (userId is not null)
        {
            request.Headers.Add(HistoryAppFactory.TestUserHeader, userId);
        }

        return await client.SendAsync(request);
    }
}
