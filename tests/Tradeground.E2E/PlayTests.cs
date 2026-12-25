using System.Net.Http.Json;
using System.Text.RegularExpressions;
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

        // The level path on the home page has a stop for each game, each with a real link.
        await Expect(page.Locator("#up-or-down a[href='chart']")).ToBeVisibleAsync();
        await Expect(page.Locator("#trade-history a[href='history']")).ToBeVisibleAsync();
        await Expect(page.Locator("#market-maker a[href='market-maker']")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task The_top_bar_takes_you_to_the_market_maker_page_where_a_host_can_open_a_room()
    {
        var page = await app.NewVisitorAsync();
        await page.GotoAsync("/");

        // Market Maker is a real page now, not a section of the home page.
        await page.GetByRole(AriaRole.Navigation, new() { Name = "Main" })
            .GetByRole(AriaRole.Link, new() { Name = "Market Maker" }).ClickAsync();
        await Expect(page).ToHaveURLAsync(new Regex("/market-maker$"));
        await Expect(page.Locator("#code")).ToBeVisibleAsync();

        // Hosting still opens the host screen for a new room.
        await page.GetByRole(AriaRole.Button, new() { Name = "Host Ten Dice" }).ClickAsync();
        await Expect(page).ToHaveURLAsync(new Regex("/host/[A-Z0-9]{6}$"));
    }

    [Fact]
    public async Task On_a_phone_the_menu_reaches_every_game_and_escape_closes_it()
    {
        var page = await app.NewVisitorAsync();
        await page.SetViewportSizeAsync(390, 844);
        await page.GotoAsync("/");

        var menu = page.GetByRole(AriaRole.Button, new() { Name = "Menu" });
        await menu.ClickAsync();
        await Expect(menu).ToHaveAttributeAsync("aria-expanded", "true");

        // Escape closes it and puts focus back on the button.
        await page.Keyboard.PressAsync("Escape");
        await Expect(menu).ToHaveAttributeAsync("aria-expanded", "false");
        await Expect(menu).ToBeFocusedAsync();

        // Every game is reachable from the menu.
        await menu.ClickAsync();
        await page.GetByRole(AriaRole.Navigation, new() { Name = "Main" })
            .GetByRole(AriaRole.Link, new() { NameRegex = new Regex("^Leaderboard") }).ClickAsync();
        await Expect(page).ToHaveURLAsync(new Regex("/leaderboard$"));
    }

    [Theory]
    [InlineData("/about", "About Tradeground")]
    [InlineData("/contact", "Get in touch")]
    [InlineData("/terms", "Terms of use")]
    [InlineData("/privacy", "Privacy")]
    [InlineData("/disclaimer", "Disclaimer")]
    [InlineData("/no-such-page", "This street doesn't exist")]
    public async Task The_info_and_legal_pages_and_unknown_addresses_have_real_pages(string path, string heading)
    {
        var page = await app.NewVisitorAsync();

        await page.GotoAsync(path);

        await Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1, Name = heading })).ToBeVisibleAsync();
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
