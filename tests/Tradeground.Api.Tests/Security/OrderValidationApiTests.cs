using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Tradeground.Contracts;
using Tradeground.Engine;

namespace Tradeground.Api.Tests.Security;

/// <summary>
/// Orders that used to crash a request (HTTP 500) or break a room now get a plain-English answer, and a
/// Market Maker host can't choose the dice on the real site.
/// </summary>
public sealed class OrderValidationApiTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    [Theory]
    [InlineData(long.MaxValue, 10_000L)]
    [InlineData(1_000L, long.MaxValue / 100)]
    public async Task A_history_order_too_big_to_add_up_is_rejected_with_a_reason_not_a_500(long quantity, long limitPrice)
    {
        using var client = factory.CreateClient();
        var seat = await PostAsync<HistorySeatView>(client, "/api/history/rooms", new CreateHistoryRequest(HistoryMode.Solo, 2, 1_000_000, false, null));

        using var response = await SendAsync(
            client, HttpMethod.Post, $"/api/history/rooms/{seat.Code}/orders",
            JsonSerializer.Serialize(new PlaceOrderRequest(Side.Buy, OrderType.Limit, quantity, limitPrice), Json),
            ApiHeaders.HistoryKey, seat.PlayerKey);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var result = (await response.Content.ReadFromJsonAsync<PlaceOrderResponse>(Json)).ShouldNotBeNull();
        result.Status.ShouldBe(OrderStatus.Rejected);
        result.RejectReason.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task A_history_stop_loss_too_big_to_add_up_is_rejected_with_a_reason_not_a_500()
    {
        using var client = factory.CreateClient();
        var seat = await PostAsync<HistorySeatView>(client, "/api/history/rooms", new CreateHistoryRequest(HistoryMode.Solo, 2, 1_000_000, false, null));

        using var response = await SendAsync(
            client, HttpMethod.Post, $"/api/history/rooms/{seat.Code}/stops",
            JsonSerializer.Serialize(new HistoryStopRequest(long.MaxValue, 9_000), Json),
            ApiHeaders.HistoryKey, seat.PlayerKey);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var result = (await response.Content.ReadFromJsonAsync<HistoryStopResponse>(Json)).ShouldNotBeNull();
        result.Stop.ShouldBeNull();
        result.RejectReason.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task A_market_maker_order_with_a_made_up_side_number_is_a_400()
    {
        using var client = factory.CreateClient();
        var room = await PostAsync<CreateRoomResponse>(client, "/api/rooms", new CreateRoomRequest("trader-dice"));
        var player = await PostAsync<JoinRoomResponse>(client, $"/api/rooms/{room.Code}/players", null);

        // JSON accepts a number for an enum, so a hand-written request can send side 7.
        using var response = await SendAsync(
            client, HttpMethod.Post, $"/api/rooms/{room.Code}/orders",
            """{"side":7,"type":"Limit","quantity":20,"limitPrice":30}""",
            ApiHeaders.TraderKey, player.TraderKey);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task A_market_maker_sell_at_an_absurd_price_is_rejected_and_the_room_keeps_working()
    {
        using var client = factory.CreateClient();
        var room = await PostAsync<CreateRoomResponse>(client, "/api/rooms", new CreateRoomRequest("trader-dice"));
        var alice = await PostAsync<JoinRoomResponse>(client, $"/api/rooms/{room.Code}/players", null);
        var bob = await PostAsync<JoinRoomResponse>(client, $"/api/rooms/{room.Code}/players", null);

        using var absurd = await SendAsync(
            client, HttpMethod.Post, $"/api/rooms/{room.Code}/orders",
            JsonSerializer.Serialize(new PlaceOrderRequest(Side.Sell, OrderType.Limit, 5, long.MaxValue / 2), Json),
            ApiHeaders.TraderKey, alice.TraderKey);
        using var buy = await SendAsync(
            client, HttpMethod.Post, $"/api/rooms/{room.Code}/orders",
            JsonSerializer.Serialize(new PlaceOrderRequest(Side.Buy, OrderType.Market, 5, null), Json),
            ApiHeaders.TraderKey, bob.TraderKey);
        using var aliceView = await SendAsync(client, HttpMethod.Get, $"/api/rooms/{room.Code}/me", null, ApiHeaders.TraderKey, alice.TraderKey);

        (await absurd.Content.ReadFromJsonAsync<PlaceOrderResponse>(Json)).ShouldNotBeNull().Status.ShouldBe(OrderStatus.Rejected);
        buy.StatusCode.ShouldBe(HttpStatusCode.OK);
        aliceView.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task On_the_real_site_a_market_maker_host_cannot_choose_the_dice()
    {
        // With a chosen seed, whoever created the room could work out every die before trading started.
        await using var production = factory.WithWebHostBuilder(web => web.UseEnvironment("Production"));
        using var client = production.CreateClient();

        var first = await SettledDiceAsync(client);
        var second = await SettledDiceAsync(client);

        first.ShouldNotBe(second, "the same requested seed must not give the same dice (ten matching dice by chance is 1 in 60 million)");
    }

    [Fact]
    public async Task In_development_a_chosen_seed_still_gives_the_same_dice_for_tests()
    {
        using var client = factory.CreateClient();

        var first = await SettledDiceAsync(client);
        var second = await SettledDiceAsync(client);

        first.ShouldBe(second);
    }

    private static async Task<string> SettledDiceAsync(HttpClient client)
    {
        var room = await PostAsync<CreateRoomResponse>(client, "/api/rooms", new CreateRoomRequest("trader-dice", Seed: 42));
        using var response = await SendAsync(client, HttpMethod.Post, $"/api/rooms/{room.Code}/settlement", null, ApiHeaders.HostKey, room.HostKey);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var settlement = (await response.Content.ReadFromJsonAsync<SettlementView>(Json)).ShouldNotBeNull();
        return string.Join(",", settlement.Dice);
    }

    private static async Task<T> PostAsync<T>(HttpClient client, string url, object? body)
        where T : class
    {
        using var response = await SendAsync(client, HttpMethod.Post, url, body is null ? null : JsonSerializer.Serialize(body, body.GetType(), Json), null, null);
        response.IsSuccessStatusCode.ShouldBeTrue($"POST {url} returned {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json)).ShouldNotBeNull();
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string url, string? json, string? header, string? key)
    {
        using var request = new HttpRequestMessage(method, new Uri(url, UriKind.Relative));
        if (header is not null)
        {
            request.Headers.Add(header, key);
        }

        if (json is not null)
        {
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        return await client.SendAsync(request);
    }
}
