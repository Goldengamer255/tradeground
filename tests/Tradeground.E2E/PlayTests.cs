using System.Net.Http.Json;
using Microsoft.Playwright;
using Tradeground.Contracts;
using static Microsoft.Playwright.Assertions;

namespace Tradeground.E2E;

/// <summary>Real people's journeys through the site, in a real browser.</summary>
[Collection(LiveAppCollection.Name)]
[Trait("Category", "E2E")]
public sealed class PlayTests(LiveApp app)
{
    [Fact]
    public async Task The_home_page_loads_the_app_and_links_to_every_game()
    {
        var page = await app.NewVisitorAsync();

        await page.GotoAsync("/");

        // Only the running Blazor app renders links, so this also proves WebAssembly started.
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = "Up or Down" }).First).ToBeVisibleAsync();
        await Expect(page.Locator("#market-maker")).ToBeVisibleAsync();
        await Expect(page.Locator("#trade-history")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task A_first_time_player_sees_how_to_play_up_or_down()
    {
        var page = await app.NewVisitorAsync(seenGuides: false);

        await page.GotoAsync("/chart");

        await Expect(page.GetByRole(AriaRole.Dialog)).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Calling_a_chart_reveals_what_happened_and_counts_the_call()
    {
        var page = await app.NewVisitorAsync();
        await page.GotoAsync("/chart");

        await page.GetByRole(AriaRole.Button, new() { Name = "Up", Exact = true }).ClickAsync();

        // The future plays out, then the result names the market (hidden until now) and offers the next chart.
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Next chart" })).ToBeVisibleAsync();
        await Expect(page.GetByText("You called up")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Two_players_in_a_market_maker_room_trade_with_each_other_live()
    {
        // The host side is driven through the API; the two players use real browsers.
        using var http = new HttpClient { BaseAddress = app.BaseAddress };
        var created = await http.PostAsJsonAsync("/api/rooms", new CreateRoomRequest("trader-dice"));
        var room = (await created.Content.ReadFromJsonAsync<CreateRoomResponse>(TradegroundJsonContext.Default.CreateRoomResponse))!;

        var seller = await JoinAsync(room.Code);
        var buyer = await JoinAsync(room.Code);

        // The seller offers 3 at 40. The buyer's screen updates over SignalR without a refresh.
        await PlaceAsync(seller, "Sell", "Limit", quantity: 3, price: 40);
        var buyerBook = buyer.Locator(".panel-book");
        await Expect(buyerBook).ToContainTextAsync("40");

        // The buyer takes it at the market; both players see the trade on the tape.
        await PlaceAsync(buyer, "Buy", "Market", quantity: 3, price: null);
        await Expect(seller.Locator(".panel-tape")).ToContainTextAsync("40");
        await Expect(buyer.Locator(".panel-tape")).ToContainTextAsync("40");
    }

    private async Task<IPage> JoinAsync(string code)
    {
        var page = await app.NewVisitorAsync();
        await page.GotoAsync($"/play/{code}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Join the game" }).ClickAsync();
        await Expect(page.Locator("#quantity")).ToBeVisibleAsync();
        return page;
    }

    private static async Task PlaceAsync(IPage page, string side, string type, int quantity, int? price)
    {
        await page.GetByRole(AriaRole.Button, new() { Name = side, Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = type, Exact = true }).ClickAsync();
        await page.Locator("#quantity").FillAsync(quantity.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (price is { } p)
        {
            await page.Locator("#price").FillAsync(p.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        await page.Locator("form button[type=submit]").ClickAsync();
    }
}
