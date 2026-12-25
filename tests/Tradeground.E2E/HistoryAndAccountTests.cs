using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Tradeground.E2E;

/// <summary>Trade Through History and accounts, in a real browser.</summary>
[Collection(LiveAppCollection.Name)]
[Trait("Category", "E2E")]
public sealed partial class HistoryAndAccountTests(LiveApp app)
{
    [Fact]
    public async Task A_solo_trade_through_history_game_plays_to_the_reveal()
    {
        var page = await app.NewVisitorAsync();
        await page.GotoAsync("/history");

        await page.GetByRole(AriaRole.Button, new() { NameRegex = StartsWith("Solo") }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Start trading" }).ClickAsync();
        await Expect(page).ToHaveURLAsync(GameAddress());

        // Buy one unit at the market price.
        await page.GetByRole(AriaRole.Button, new() { NameRegex = BuyNow() }).ClickAsync();
        await Expect(page.GetByText(BoughtOrOwned()).First).ToBeVisibleAsync();

        // Jump the clock past the longest time limit: every remaining candle plays, the game ends, and
        // only now does the page name the market and compare the player with buying and holding.
        app.Clock.Advance(TimeSpan.FromMinutes(7));
        await Expect(page.GetByText(BuyAndHold()).First).ToBeVisibleAsync();
    }

    [DatabaseFact]
    public async Task Signing_up_saves_your_up_or_down_calls_to_your_dashboard()
    {
        var page = await app.NewVisitorAsync();
        var name = await SignUpAsync(page);

        // One Up or Down call, then the dashboard shows it was saved.
        await page.GotoAsync("/chart");
        await page.GetByRole(AriaRole.Button, new() { Name = "Up", Exact = true }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Next chart" })).ToBeVisibleAsync();

        await page.GotoAsync("/me");
        await Expect(page.GetByText(name).First).ToBeVisibleAsync();
        await Expect(page.GetByText(OneCall()).First).ToBeVisibleAsync();
    }

    /// <summary>
    /// The front of the house on a wide screen: the name sign and the streak lantern sit side by side and
    /// never on top of each other. They once did, because the home page's teaser shared the class name
    /// "house" and its two-column grid squeezed the whole header into 40% of the card; and the lantern
    /// shared "lantern" with Up or Down's small lanterns.
    /// </summary>
    [DatabaseFact]
    public async Task On_a_wide_screen_the_dashboards_name_and_streak_sit_side_by_side()
    {
        var page = await app.NewVisitorAsync();
        await page.SetViewportSizeAsync(1313, 900);
        await SignUpAsync(page);

        await page.GotoAsync("/me");
        var front = await BoxOf(page, ".house-front");
        var sign = await BoxOf(page, ".house-sign");
        var lantern = await BoxOf(page, ".house-lantern");

        Assert.True(front.Width > 0.9 * (await BoxOf(page, ".house")).Width, "the front of the house fills its card");
        Assert.True(sign.X + sign.Width <= lantern.X, $"the name sign ({sign.X}-{sign.X + sign.Width}) ends before the lantern starts ({lantern.X})");
        Assert.True(sign.Width > 300, $"the name sign has room ({sign.Width}px)");

        // The lantern picture is drawn at its own size, not as one of Up or Down's small lanterns
        // (they once shared the class name "lantern", which shrank this one to 18px).
        var picture = await BoxOf(page, ".house-lantern svg.lantern");
        Assert.True(picture.Width >= 70, $"the streak lantern is full size ({picture.Width}px wide)");
    }

    /// <summary>Creates an account with a made-up name and signs in; returns the display name.</summary>
    private static async Task<string> SignUpAsync(IPage page)
    {
        var name = $"Tester{Random.Shared.Next(1000, 9999)}";
        await page.GotoAsync("/account?create=true");

        await page.Locator("#email").FillAsync($"{name.ToLowerInvariant()}{Random.Shared.Next(1000, 9999)}@example.test");
        await page.Locator("#display-name").FillAsync(name);
        await page.Locator("#password").FillAsync("a long enough test passphrase");
        await page.Locator("form button[type=submit]").ClickAsync();

        // Signed in: the top bar now shows the player's name.
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = name })).ToBeVisibleAsync();
        return name;
    }

    private static async Task<LocatorBoundingBoxResult> BoxOf(IPage page, string selector)
    {
        var locator = page.Locator(selector).First;
        await Expect(locator).ToBeVisibleAsync();
        return await locator.BoundingBoxAsync() ?? throw new InvalidOperationException($"{selector} has no box");
    }

    private static Regex StartsWith(string text) => new($"^{Regex.Escape(text)}");

    [GeneratedRegex("/history/[A-Z0-9]{6}$")]
    private static partial Regex GameAddress();

    [GeneratedRegex(@"^Buy \d")]
    private static partial Regex BuyNow();

    [GeneratedRegex(@"Bought|1 unit", RegexOptions.IgnoreCase)]
    private static partial Regex BoughtOrOwned();

    [GeneratedRegex("buy(ing)?[- ]and[- ]hold", RegexOptions.IgnoreCase)]
    private static partial Regex BuyAndHold();

    [GeneratedRegex(@"\b1 call\b|\bcalls?\b", RegexOptions.IgnoreCase)]
    private static partial Regex OneCall();
}
