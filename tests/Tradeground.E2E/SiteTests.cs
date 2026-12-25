using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Tradeground.E2E;

/// <summary>
/// The site around the games: the top bar, the footer, the phone menu, the 404 page, the legal pages,
/// the colour schemes, reduced motion, and a clean console (no script errors, nothing blocked by the
/// Content Security Policy) on every page.
/// </summary>
[Collection(LiveAppCollection.Name)]
[Trait("Category", "E2E")]
public sealed partial class SiteTests(LiveApp app)
{
    /// <summary>
    /// Every page reachable from the top bar or the footer, with the h1 it should show. The account pages
    /// show a different h1 when the server has no database (accounts switched off), so both are allowed.
    /// </summary>
    public static TheoryData<string, string> Pages => new()
    {
        { "/", "Learn to trade by playing." },
        { "/chart", "^Up or down\\?$" },
        { "/history", "^Trade a real market\\. Find out which one at the end\\.$" },
        { "/market-maker", "^Market Maker$" },
        { "/leaderboard", "^(The town noticeboard|Leaderboards are switched off here)$" },
        { "/about", "^About Tradeground$" },
        { "/contact", "^Get in touch$" },
        { "/account", "^(Sign in|Accounts are switched off here)$" },
        { "/account?create=true", "^(Create an account|Accounts are switched off here)$" },
        { "/me", "^(Sign in to see your dashboard|Accounts are switched off here)$" },
        { "/terms", "^Terms of use$" },
        { "/privacy", "^Privacy$" },
        { "/disclaimer", "^Disclaimer$" },
    };

    [Theory]
    [InlineData("Home", "/$", "Learn to trade by playing.")]
    [InlineData("Up or Down", "/chart$", "^Up or down\\?$")]
    [InlineData("Trade Through History", "/history$", "^Trade a real market\\.")]
    [InlineData("Market Maker", "/market-maker$", "^Market Maker$")]
    [InlineData("Leaderboard", "/leaderboard$", "^(The town noticeboard|Leaderboards are switched off here)$")]
    public async Task Every_top_bar_link_opens_its_page(string link, string url, string heading)
    {
        var page = await app.NewVisitorAsync();
        await page.GotoAsync("/about");
        await ExpectHeadingAsync(page, "^About Tradeground$");

        // Each link's accessible name starts with its label, then the small description under it.
        await MainNav(page).GetByRole(AriaRole.Link, new() { NameRegex = new Regex($"^{Regex.Escape(link)}") }).ClickAsync();

        await Expect(page).ToHaveURLAsync(new Regex(url));
        await ExpectHeadingAsync(page, heading);
        await ExpectNotLostAsync(page);
    }

    [Theory]
    [InlineData("Up or Down", "/chart$", "^Up or down\\?$")]
    [InlineData("Trade Through History", "/history$", "^Trade a real market\\.")]
    [InlineData("Market Maker", "/market-maker$", "^Market Maker$")]
    [InlineData("Leaderboard", "/leaderboard$", "^(The town noticeboard|Leaderboards are switched off here)$")]
    [InlineData("About Tradeground", "/about$", "^About Tradeground$")]
    [InlineData("How it's built", "/about#built$", "^About Tradeground$")]
    [InlineData("Data and credits", "/about#data$", "^About Tradeground$")]
    [InlineData("Contact", "/contact$", "^Get in touch$")]
    [InlineData("Sign in", "/account$", "^(Sign in|Accounts are switched off here)$")]
    [InlineData("Create an account", "/account\\?create=true$", "^(Create an account|Accounts are switched off here)$")]
    [InlineData("Your dashboard", "/me$", "^(Sign in to see your dashboard|Accounts are switched off here)$")]
    [InlineData("Terms of use", "/terms$", "^Terms of use$")]
    [InlineData("Privacy", "/privacy$", "^Privacy$")]
    [InlineData("Disclaimer", "/disclaimer$", "^Disclaimer$")]
    public async Task Every_footer_link_opens_its_page(string link, string url, string heading)
    {
        var page = await app.NewVisitorAsync();
        await page.GotoAsync("/contact");
        await ExpectHeadingAsync(page, "^Get in touch$");

        await FooterNav(page).GetByRole(AriaRole.Link, new() { Name = link, Exact = true }).ClickAsync();

        await Expect(page).ToHaveURLAsync(new Regex(url));
        await ExpectHeadingAsync(page, heading);
        await ExpectNotLostAsync(page);
    }

    [Fact]
    public async Task The_footer_links_to_the_code_on_github_without_giving_it_the_page()
    {
        var page = await app.NewVisitorAsync();
        await page.GotoAsync("/");

        var github = page.Locator("footer").GetByRole(AriaRole.Link, new() { Name = "Code on GitHub", Exact = true });
        await Expect(github).ToHaveAttributeAsync("href", new Regex("^https://github\\.com/"));
        await Expect(github).ToHaveAttributeAsync("rel", new Regex("noopener"));
    }

    [Fact]
    public async Task On_a_phone_the_menu_shows_every_link_and_closes_on_escape_and_after_navigating()
    {
        var page = await app.NewVisitorAsync();
        await page.SetViewportSizeAsync(375, 812);
        await page.GotoAsync("/");
        await ExpectHeadingAsync(page, "Learn to trade by playing.");

        var button = page.GetByRole(AriaRole.Button, new() { Name = "Menu" });
        var nav = MainNav(page);

        // Closed: the button says so and the links are folded away.
        await Expect(button).ToHaveAttributeAsync("aria-expanded", "false");
        await Expect(nav.GetByRole(AriaRole.Link, new() { NameRegex = new Regex("^Leaderboard") })).Not.ToBeVisibleAsync();

        // Open: every main place and the footer pages that only the phone menu repeats.
        await button.ClickAsync();
        await Expect(button).ToHaveAttributeAsync("aria-expanded", "true");
        foreach (var name in new[] { "Home", "Up or Down", "Trade Through History", "Market Maker", "Leaderboard" })
        {
            await Expect(nav.GetByRole(AriaRole.Link, new() { NameRegex = new Regex($"^{Regex.Escape(name)}") })).ToBeVisibleAsync();
        }

        foreach (var name in new[] { "About", "Contact", "Disclaimer" })
        {
            await Expect(nav.GetByRole(AriaRole.Link, new() { Name = name, Exact = true })).ToBeVisibleAsync();
        }

        // Opening moves focus into the menu, to its first link.
        await Expect(nav.GetByRole(AriaRole.Link).First).ToBeFocusedAsync();

        // Escape closes it and gives focus back to the button.
        await page.Keyboard.PressAsync("Escape");
        await Expect(button).ToHaveAttributeAsync("aria-expanded", "false");
        await Expect(button).ToBeFocusedAsync();
        await Expect(nav.GetByRole(AriaRole.Link, new() { NameRegex = new Regex("^Leaderboard") })).Not.ToBeVisibleAsync();

        // Following a link closes it too, and the new page is underneath.
        await button.ClickAsync();
        await nav.GetByRole(AriaRole.Link, new() { Name = "Contact", Exact = true }).ClickAsync();
        await Expect(page).ToHaveURLAsync(new Regex("/contact$"));
        await ExpectHeadingAsync(page, "^Get in touch$");
        await Expect(button).ToHaveAttributeAsync("aria-expanded", "false");
        await Expect(nav.GetByRole(AriaRole.Link, new() { Name = "Contact", Exact = true })).Not.ToBeVisibleAsync();
    }

    [Theory]
    [InlineData("/no-such-page")]
    [InlineData("/chart/extra/segments")]
    [InlineData("/TERMS-and-more")]
    public async Task An_unknown_address_shows_the_lost_page_with_a_way_home(string path)
    {
        var page = await app.NewVisitorAsync();

        // The server hands every unknown address to the app (so deep links work); the app shows the 404.
        await page.GotoAsync(path);

        await ExpectHeadingAsync(page, "^This street doesn't exist$");
        await Expect(page).ToHaveTitleAsync(new Regex("^Page not found"));

        await page.GetByRole(AriaRole.Link, new() { Name = "Back to the town square" }).ClickAsync();
        await Expect(page).ToHaveURLAsync(new Regex($"^{Regex.Escape(app.BaseAddress.ToString())}$"));
        await ExpectHeadingAsync(page, "Learn to trade by playing.");
    }

    [Theory]
    [InlineData("/terms", "Terms of use")]
    [InlineData("/privacy", "Privacy")]
    [InlineData("/disclaimer", "Disclaimer")]
    public async Task Each_legal_page_marks_itself_and_links_to_the_others(string path, string current)
    {
        var legal = new Dictionary<string, (string Path, string Heading)>
        {
            ["Terms of use"] = ("/terms", "^Terms of use$"),
            ["Privacy"] = ("/privacy", "^Privacy$"),
            ["Disclaimer"] = ("/disclaimer", "^Disclaimer$"),
        };

        var page = await app.NewVisitorAsync();
        await page.GotoAsync(path);
        await ExpectHeadingAsync(page, legal[current].Heading);

        var side = page.GetByRole(AriaRole.Navigation, new() { Name = "Info and legal pages" });
        await Expect(side.GetByRole(AriaRole.Link, new() { Name = current, Exact = true })).ToHaveClassAsync(new Regex("\\bactive\\b"));
        await Expect(side.GetByText(new Regex("^Last updated:"))).ToBeVisibleAsync();

        foreach (var (name, (otherPath, heading)) in legal.Where(entry => entry.Key != current))
        {
            await side.GetByRole(AriaRole.Link, new() { Name = name, Exact = true }).ClickAsync();
            await Expect(page).ToHaveURLAsync(new Regex($"{Regex.Escape(otherPath)}$"));
            await ExpectHeadingAsync(page, heading);
            await Expect(side.GetByRole(AriaRole.Link, new() { Name = name, Exact = true })).ToHaveClassAsync(new Regex("\\bactive\\b"));
            await Expect(side.GetByRole(AriaRole.Link, new() { Name = current, Exact = true })).Not.ToHaveClassAsync(new Regex("\\bactive\\b"));

            await page.GoBackAsync();
            await ExpectHeadingAsync(page, legal[current].Heading);
        }
    }

    /// <summary>
    /// There is no theme switch on the site: it follows the device's light or dark setting. So instead of
    /// a toggle this checks that both schemes really apply, and that the choice survives a reload.
    /// </summary>
    [Fact]
    public async Task The_site_follows_the_devices_light_or_dark_setting_across_reloads()
    {
        var page = await app.NewVisitorAsync();

        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light });
        await page.GotoAsync("/");
        await ExpectHeadingAsync(page, "Learn to trade by playing.");
        var light = await SchemeAsync(page);
        Assert.Equal("light", light.Name);

        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
        var dark = await SchemeAsync(page);
        Assert.Equal("dark", dark.Name);
        Assert.NotEqual(light.Background, dark.Background);
        Assert.NotEqual(light.Text, dark.Text);

        // Dark text on a light page, light text on a dark page.
        Assert.True(Luminance(light.Background) > Luminance(light.Text), $"Light scheme: {light.Text} on {light.Background}");
        Assert.True(Luminance(dark.Background) < Luminance(dark.Text), $"Dark scheme: {dark.Text} on {dark.Background}");

        await page.ReloadAsync();
        await ExpectHeadingAsync(page, "Learn to trade by playing.");
        Assert.Equal(dark, await SchemeAsync(page));
    }

    [Theory]
    [MemberData(nameof(Pages))]
    public async Task Every_page_loads_without_console_errors_or_blocked_content(string path, string heading)
    {
        var page = await app.NewVisitorAsync();
        var problems = new List<string>();
        page.Console += (_, message) =>
        {
            if (message.Type == "error" || message.Text.Contains("Refused to", StringComparison.Ordinal))
            {
                problems.Add($"console {message.Type}: {message.Text}");
            }
        };
        page.PageError += (_, error) => problems.Add($"page error: {error}");

        var response = await page.GotoAsync(path);
        Assert.NotNull(response);
        Assert.Equal(200, response.Status);
        await ExpectHeadingAsync(page, heading);
        await ExpectNotLostAsync(page);

        // Wait until the network is quiet so late requests (the account check, the chart data) have
        // finished and any error they cause has reached the console.
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);

        Assert.True(problems.Count == 0, $"{path}:\n{string.Join('\n', problems)}");
    }

    /// <summary>
    /// On the narrowest common phone (320px), nothing pokes out past the right edge. A page can look
    /// fine because the body hides the overflow, while a card is still cut off, so this checks every
    /// element, not only the page's scroll width. Things inside a box that scrolls on purpose (the
    /// town picture) are allowed to be wider than the screen.
    /// </summary>
    [Theory]
    [MemberData(nameof(Pages))]
    public async Task Every_page_fits_the_narrowest_phone_without_anything_cut_off(string path, string heading)
    {
        var page = await app.NewVisitorAsync();
        await page.SetViewportSizeAsync(320, 700);
        await page.GotoAsync(path);
        await ExpectHeadingAsync(page, heading);
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);

        var cutOff = await page.EvaluateAsync<string[]>(
            """
            () => {
              const width = document.documentElement.clientWidth;
              const insideScroller = el => {
                for (let a = el.parentElement; a && a !== document.body; a = a.parentElement) {
                  if (getComputedStyle(a).overflowX !== 'visible' && a.getBoundingClientRect().right <= width + 1) return true;
                }
                return false;
              };
              const found = [...document.querySelectorAll('body *')]
                .filter(el => { const r = el.getBoundingClientRect(); return r.width > 0 && r.right > width + 1 && !insideScroller(el); })
                .map(el => `${el.tagName.toLowerCase()}.${[...el.classList].join('.')} ends at ${Math.round(el.getBoundingClientRect().right)}px`);
              if (document.documentElement.scrollWidth > width) found.unshift(`page scrolls sideways to ${document.documentElement.scrollWidth}px`);
              return found.slice(0, 10);
            }
            """);

        Assert.True(cutOff.Length == 0, $"{path} at 320px wide:\n{string.Join('\n', cutOff)}");
    }

    [Theory]
    [MemberData(nameof(Pages))]
    public async Task Every_page_stops_moving_when_the_device_asks_for_reduced_motion(string path, string heading)
    {
        var page = await app.NewVisitorAsync();
        await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.Reduce });

        await page.GotoAsync(path);
        await ExpectHeadingAsync(page, heading);
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);

        // Every element (and its ::before and ::after) either has no animation, or only ones that run
        // once and finish at once. Nothing loops, nothing takes visible time.
        var moving = await page.EvaluateAsync<string[]>(
            """
            () => {
              const seconds = value => value.trim().endsWith('ms') ? parseFloat(value) / 1000 : parseFloat(value);
              const found = [];
              for (const element of document.querySelectorAll('*')) {
                for (const pseudo of [null, '::before', '::after']) {
                  const style = getComputedStyle(element, pseudo);
                  if (style.animationName === 'none') continue;
                  const durations = style.animationDuration.split(',').map(seconds);
                  const counts = style.animationIterationCount.split(',').map(s => s.trim());
                  if (durations.some(d => d > 0.01) || counts.includes('infinite')) {
                    const id = element.tagName.toLowerCase() + (element.id ? '#' + element.id : '') +
                      (typeof element.className === 'string' && element.className ? '.' + element.className.trim().split(/\s+/).join('.') :
                       element.getAttribute('class') ? '.' + element.getAttribute('class').trim().split(/\s+/).join('.') : '') +
                      (pseudo ?? '');
                    found.push(`${id}: ${style.animationName} ${style.animationDuration} x${style.animationIterationCount}`);
                  }
                }
              }
              return found;
            }
            """);

        Assert.True(moving.Length == 0, $"{path} still animates:\n{string.Join('\n', moving)}");
    }

    private static ILocator MainNav(IPage page) => page.GetByRole(AriaRole.Navigation, new() { Name = "Main" });

    private static ILocator FooterNav(IPage page) => page.GetByRole(AriaRole.Navigation, new() { Name = "Footer" });

    private static Task ExpectHeadingAsync(IPage page, string pattern) =>
        Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1, NameRegex = new Regex(pattern) })).ToBeVisibleAsync();

    private static Task ExpectNotLostAsync(IPage page) =>
        Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1, Name = "This street doesn't exist" })).ToHaveCountAsync(0);

    private static async Task<ColourScheme> SchemeAsync(IPage page)
    {
        var json = await page.EvaluateAsync<JsonElement>(
            """
            () => {
              const style = getComputedStyle(document.body);
              return {
                scheme: matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light',
                background: getComputedStyle(document.documentElement).backgroundColor !== 'rgba(0, 0, 0, 0)'
                  ? getComputedStyle(document.documentElement).backgroundColor
                  : style.backgroundColor,
                text: style.color,
              };
            }
            """);
        return new ColourScheme(json.GetProperty("scheme").GetString()!, json.GetProperty("background").GetString()!, json.GetProperty("text").GetString()!);
    }

    /// <summary>Relative brightness of a computed "rgb(r, g, b)" colour, 0 (black) to 1 (white).</summary>
    private static double Luminance(string rgb)
    {
        var parts = Channels().Matches(rgb).Select(m => double.Parse(m.Value, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        return ((0.2126 * parts[0]) + (0.7152 * parts[1]) + (0.0722 * parts[2])) / 255;
    }

    [GeneratedRegex(@"\d+(\.\d+)?")]
    private static partial Regex Channels();

    private sealed record ColourScheme(string Name, string Background, string Text);
}
