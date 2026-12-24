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
        var name = $"Tester{Random.Shared.Next(1000, 9999)}";
        await page.GotoAsync("/account?create=true");

        await page.Locator("#email").FillAsync($"{name.ToLowerInvariant()}@example.test");
        await page.Locator("#display-name").FillAsync(name);
        await page.Locator("#password").FillAsync("a long enough test passphrase");
        await page.Locator("form button[type=submit]").ClickAsync();

        // Signed in: the top bar now shows the player's name.
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = name })).ToBeVisibleAsync();

        // One Up or Down call, then the dashboard shows it was saved.
        await page.GotoAsync("/chart");
        await page.GetByRole(AriaRole.Button, new() { Name = "Up", Exact = true }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Next chart" })).ToBeVisibleAsync();

        await page.GotoAsync("/me");
        await Expect(page.GetByText(name).First).ToBeVisibleAsync();
        await Expect(page.GetByText(OneCall()).First).ToBeVisibleAsync();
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
