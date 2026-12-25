using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Tradeground.Api.Security;
using Tradeground.Contracts;
using Tradeground.Engine;

namespace Tradeground.Api.Tests.Security;

/// <summary>
/// The real app with tiny rate limits, so a test can hit them in a few requests. Each test makes its own,
/// so no test sees another's used-up allowance.
/// </summary>
public sealed class LimitedApp(int newGames = 1_000, int trades = 1_000, int apiRequests = 10_000) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("RateLimits:NewGamesBurst", newGames.ToString(CultureInfo.InvariantCulture));
        builder.UseSetting("RateLimits:NewGamesPerMinute", "1");
        builder.UseSetting("RateLimits:TradesBurst", trades.ToString(CultureInfo.InvariantCulture));
        builder.UseSetting("RateLimits:TradesPerSecond", "1");
        builder.UseSetting("RateLimits:ApiRequestsBurst", apiRequests.ToString(CultureInfo.InvariantCulture));
        builder.UseSetting("RateLimits:ApiRequestsPerSecond", "1");
    }
}

public sealed class RateLimitTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    [Fact]
    public async Task One_address_starting_too_many_games_gets_429_with_retry_after_and_a_reason()
    {
        await using var app = new LimitedApp(newGames: 3);
        using var client = app.CreateClient();

        var statuses = new List<HttpStatusCode>();
        HttpResponseMessage? last = null;
        for (var i = 0; i < 4; i++)
        {
            last?.Dispose();
            last = await CreateHistoryGameAsync(client, from: "203.0.113.10");
            statuses.Add(last.StatusCode);
        }

        using var refused = last!;
        statuses.ShouldBe([HttpStatusCode.Created, HttpStatusCode.Created, HttpStatusCode.Created, HttpStatusCode.TooManyRequests]);
        int.Parse(refused.Headers.GetValues("Retry-After").ShouldHaveSingleItem(), CultureInfo.InvariantCulture).ShouldBeGreaterThan(0);
        refused.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        var problem = (await refused.Content.ReadFromJsonAsync<ProblemDetails>(Json)).ShouldNotBeNull();
        problem.Status.ShouldBe(429);
        problem.Detail.ShouldNotBeNull().ShouldContain("Wait");
    }

    [Fact]
    public async Task The_limit_is_per_address_so_another_school_is_not_affected()
    {
        await using var app = new LimitedApp(newGames: 1);
        using var client = app.CreateClient();

        using var first = await CreateHistoryGameAsync(client, from: "203.0.113.20");
        using var again = await CreateHistoryGameAsync(client, from: "203.0.113.20");
        using var elsewhere = await CreateHistoryGameAsync(client, from: "198.51.100.7");

        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        again.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        elsewhere.StatusCode.ShouldBe(HttpStatusCode.Created, "the real address comes from the proxy's X-Forwarded-For");
    }

    [Fact]
    public async Task Only_the_address_added_by_the_proxy_counts_so_a_made_up_one_does_not_dodge_the_limit()
    {
        await using var app = new LimitedApp(newGames: 1);
        using var client = app.CreateClient();

        // A client can put anything in X-Forwarded-For; Azure's proxy then adds the real address at the end.
        using var first = await CreateHistoryGameAsync(client, from: "1.1.1.1, 203.0.113.30");
        using var spoofed = await CreateHistoryGameAsync(client, from: "2.2.2.2, 203.0.113.30");

        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        spoofed.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task A_class_of_30_behind_one_school_address_can_all_start_games_at_once_with_the_default_limits()
    {
        await using var app = new WebApplicationFactory<Program>();
        using var client = app.CreateClient();

        var created = new List<HttpStatusCode>();
        for (var student = 0; student < 30; student++)
        {
            using var chart = await SendAsync(client, HttpMethod.Post, "/api/charts", new TimeframeRequest("1h"), from: "203.0.113.40");
            using var game = await CreateHistoryGameAsync(client, from: "203.0.113.40");
            created.Add(chart.StatusCode);
            created.Add(game.StatusCode);
        }

        created.ShouldAllBe(s => s == HttpStatusCode.Created);
    }

    [Fact]
    public async Task Flooding_a_room_with_orders_is_slowed_down()
    {
        await using var app = new LimitedApp(trades: 3);
        using var client = app.CreateClient();
        using var created = await CreateHistoryGameAsync(client, from: "203.0.113.50");
        var seat = (await created.Content.ReadFromJsonAsync<HistorySeatView>(Json)).ShouldNotBeNull();

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 10; i++)
        {
            using var order = await SendAsync(
                client,
                HttpMethod.Post,
                $"/api/history/rooms/{seat.Code}/orders",
                new PlaceOrderRequest(Side.Buy, OrderType.Market, 1, null),
                from: "203.0.113.50",
                historyKey: seat.PlayerKey);
            statuses.Add(order.StatusCode);
        }

        statuses.Take(3).ShouldAllBe(s => s == HttpStatusCode.OK);
        statuses.ShouldContain(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task Market_maker_rooms_and_seats_use_the_new_game_allowance()
    {
        await using var app = new LimitedApp(newGames: 2);
        using var client = app.CreateClient();

        using var room = await SendAsync(client, HttpMethod.Post, "/api/rooms", new CreateRoomRequest("trader-dice"), from: "203.0.113.60");
        var code = (await room.Content.ReadFromJsonAsync<CreateRoomResponse>(Json)).ShouldNotBeNull().Code;
        using var seat = await SendAsync(client, HttpMethod.Post, $"/api/rooms/{code}/players", null, from: "203.0.113.60");
        using var tooMany = await SendAsync(client, HttpMethod.Post, $"/api/rooms/{code}/players", null, from: "203.0.113.60");

        room.StatusCode.ShouldBe(HttpStatusCode.Created);
        seat.StatusCode.ShouldBe(HttpStatusCode.OK);
        tooMany.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task Every_api_address_has_an_overall_ceiling_but_the_web_page_never_does()
    {
        await using var app = new LimitedApp(apiRequests: 5);
        using var client = app.CreateClient();

        var api = new List<HttpStatusCode>();
        var page = new List<HttpStatusCode>();
        for (var i = 0; i < 8; i++)
        {
            using var modes = await SendAsync(client, HttpMethod.Get, "/api/modes", null, from: "203.0.113.70");
            using var home = await SendAsync(client, HttpMethod.Get, "/", null, from: "203.0.113.70");
            api.Add(modes.StatusCode);
            page.Add(home.StatusCode);
        }

        api.Take(5).ShouldAllBe(s => s == HttpStatusCode.OK);
        api.ShouldContain(HttpStatusCode.TooManyRequests);
        page.ShouldAllBe(s => s == HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("203.0.113.9", "203.0.113.9")]
    [InlineData("::ffff:203.0.113.9", "203.0.113.9")]
    [InlineData("2001:db8:1234:5678:aaaa:bbbb:cccc:dddd", "2001:db8:1234:5678::/64")]
    [InlineData("2001:db8:1234:5678::1", "2001:db8:1234:5678::/64")]
    public void A_client_is_its_ipv4_address_or_its_whole_ipv6_block(string address, string key)
    {
        var http = new DefaultHttpContext();
        http.Connection.RemoteIpAddress = IPAddress.Parse(address);

        ClientAddress.KeyFor(http).ShouldBe(key);
    }

    private static Task<HttpResponseMessage> CreateHistoryGameAsync(HttpClient client, string from) =>
        SendAsync(client, HttpMethod.Post, "/api/history/rooms", new CreateHistoryRequest(HistoryMode.Solo, 2, 1_000_000, false, null), from);

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client, HttpMethod method, string url, object? body, string from, string? historyKey = null)
    {
        using var request = new HttpRequestMessage(method, new Uri(url, UriKind.Relative));
        request.Headers.Add("X-Forwarded-For", from);
        if (historyKey is not null)
        {
            request.Headers.Add(ApiHeaders.HistoryKey, historyKey);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body, body.GetType(), options: Json);
        }

        return await client.SendAsync(request);
    }
}
