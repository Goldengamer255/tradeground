using System.Text.RegularExpressions;
using Tradeground.Web.Components;
using Tradeground.Web.Layout;
using Tradeground.Web.Tests.Support;
using static Tradeground.Web.Tests.Support.StaticRender;

namespace Tradeground.Web.Tests;

public sealed class NavBarTests
{
    [Fact]
    public async Task The_menu_button_starts_closed_and_controls_the_menu()
    {
        await using var render = new StaticRender("chart");
        var html = await render.Render<NavBar>();

        var button = Tags(html, "button").Single(tag => Classes(tag).Contains("menu-btn"));
        Attribute(button, "aria-expanded").ShouldBe("false");
        Attribute(button, "type").ShouldBe("button");
        var menu = Tags(html, "nav").Single();
        Attribute(menu, "id").ShouldBe(Attribute(button, "aria-controls"));
        Attribute(menu, "aria-label").ShouldBe("Main");
        html.ShouldNotContain("nav-scrim", customMessage: "the tap-outside layer belongs to the open menu only");
    }

    [Fact]
    public async Task Links_to_every_game_and_the_footer_pages_for_phones()
    {
        await using var render = new StaticRender();
        var hrefs = Hrefs(await render.Render<NavBar>());

        hrefs.ShouldBe(["", "", "chart", "history", "market-maker", "leaderboard", "about", "contact", "disclaimer"]);
        hrefs.ShouldAllBe(href => WebSource.IsRoutable(href));
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("chart", "chart")]
    [InlineData("market-maker", "market-maker")]
    [InlineData("history/ABC123", "history")]
    [InlineData("about", "about")]
    public async Task Marks_the_place_you_are_in(string path, string expected)
    {
        await using var render = new StaticRender(path);
        var html = await render.Render<NavBar>();

        Tags(html, "a").Where(tag => Classes(tag).Contains("active")).Select(tag => Attribute(tag, "href")).ShouldBe([expected]);
    }

    [Fact]
    public async Task The_logo_has_a_name_and_its_drawing_is_hidden()
    {
        await using var render = new StaticRender();
        var html = await render.Render<NavBar>();

        var logo = Tags(html, "a").Single(tag => Classes(tag).Contains("logo"));
        Attribute(logo, "aria-label").ShouldBe("Tradeground, home");
        Tags(html, "svg").ShouldAllBe(svg => Attribute(svg, "aria-hidden") == "true");
    }

    [Fact]
    public async Task Shows_sign_in_only_when_the_server_has_accounts()
    {
        await using (var off = new StaticRender())
        {
            Hrefs(await off.Render<NavBar>()).ShouldNotContain("account");
        }

        await using var on = new StaticRender(accountStatus: """{"enabled":true,"user":null}""");
        var html = await on.Render<NavBar>();
        var link = Tags(html, "a").Single(tag => Classes(tag).Contains("account-link"));
        Attribute(link, "href").ShouldBe("account");
    }

    [Fact]
    public async Task A_signed_in_player_sees_their_name_and_initial()
    {
        const string status = """{"enabled":true,"user":{"displayName":"tanu","email":"t@example.test","createdAt":"2026-01-01T00:00:00Z"}}""";
        await using var render = new StaticRender(accountStatus: status);
        var html = await render.Render<NavBar>();

        var link = Regex.Match(html, "<a class=\"account-link signed-in\"[^>]*>.*?</a>", RegexOptions.Singleline).Value;
        Attribute(link, "href").ShouldBe("me");
        link.ShouldContain(">T</span>");
        link.ShouldContain(">tanu</span>");
    }
}

public sealed class ScrollToFragmentTests
{
    [Fact]
    public async Task Following_a_link_to_a_section_scrolls_to_it()
    {
        await using var render = new StaticRender("market-maker");
        await render.Render<ScrollToFragment>();
        var before = render.Js.Calls.Count;

        await render.Dispatcher.InvokeAsync(() => render.Navigation.NavigateTo("market-maker#join"));
        await WaitFor(() => render.Js.Calls.Count > before);

        render.Js.Calls[^1].Identifier.ShouldBe("tradeground.scrollToId");
        render.Js.Calls[^1].Args.ShouldBe(["join"]);
    }

    [Fact]
    public async Task An_address_without_a_section_does_not_scroll()
    {
        await using var render = new StaticRender("about");
        await render.Render<ScrollToFragment>();

        await render.Dispatcher.InvokeAsync(() => render.Navigation.NavigateTo("contact"));
        await Task.Delay(50);

        render.Js.Calls.ShouldNotContain(call => call.Identifier == "tradeground.scrollToId");
    }

    [Fact]
    public async Task Draws_nothing()
    {
        await using var render = new StaticRender("about#data");

        (await render.Render<ScrollToFragment>()).Trim().ShouldBeEmpty();
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++)
        {
            await Task.Delay(10);
        }

        condition().ShouldBeTrue("timed out waiting for the JavaScript call");
    }
}
