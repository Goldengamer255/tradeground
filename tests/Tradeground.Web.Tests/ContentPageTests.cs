using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Tradeground.Web.Components;
using Tradeground.Web.Layout;
using Tradeground.Web.Services;
using Tradeground.Web.Tests.Support;
using static Tradeground.Web.Tests.Support.StaticRender;

namespace Tradeground.Web.Tests;

/// <summary>
/// The info and legal pages, rendered to HTML: each has one heading, the side menu that links to all
/// the others with the current one marked, and only links that go somewhere.
/// </summary>
public sealed class ContentPageTests
{
    private static readonly string[] DocPages = ["about", "contact", "terms", "privacy", "disclaimer"];

    public static TheoryData<string> Pages() => [.. DocPages];

    [Theory]
    [MemberData(nameof(Pages))]
    public async Task Each_page_renders_with_one_heading(string path)
    {
        var html = await RenderPage(path);

        Tags(html, "h1").Count.ShouldBe(1, "one h1 per page: focus moves there after navigating");
        Tags(html, "main").Count.ShouldBe(1);
    }

    [Theory]
    [MemberData(nameof(Pages))]
    public async Task Each_page_links_to_every_other_info_page_and_marks_itself(string path)
    {
        var html = await RenderPage(path);
        var menu = DocNav(html);
        var links = Tags(menu, "a");

        links.Select(tag => Attribute(tag, "href")).ShouldBe(DocPages, ignoreOrder: true);
        links.Where(tag => Classes(tag).Contains("active")).Select(tag => Attribute(tag, "href")).ShouldBe([path]);
    }

    [Theory]
    [InlineData("about", false)]
    [InlineData("contact", false)]
    [InlineData("terms", true)]
    [InlineData("privacy", true)]
    [InlineData("disclaimer", true)]
    public async Task Only_the_legal_pages_show_when_they_were_last_updated(string path, bool legal)
    {
        var html = await RenderPage(path);

        DocNav(html).Contains("Last updated", StringComparison.Ordinal).ShouldBe(legal);
    }

    [Fact]
    public async Task The_disclaimer_points_to_the_terms_and_privacy_pages_in_its_text()
    {
        var html = await RenderPage("disclaimer");
        var article = html[html.IndexOf("<article", StringComparison.Ordinal)..];

        Hrefs(article).ShouldContain("terms");
        Hrefs(article).ShouldContain("privacy");
    }

    [Theory]
    [MemberData(nameof(Pages))]
    public async Task Every_rendered_link_goes_somewhere(string path)
    {
        var html = await RenderPage(path);

        foreach (var href in Hrefs(html).Where(href => !href.StartsWith("http", StringComparison.Ordinal)))
        {
            WebSource.IsRoutable(href).ShouldBeTrue($"/{path} renders a link to \"{href}\"");
        }
    }

    [Theory]
    [MemberData(nameof(Pages))]
    public async Task Rendered_pages_have_no_inline_styles_and_every_drawing_is_hidden_or_named(string path)
    {
        var html = await RenderPage(path);

        html.ShouldNotContain("style=");
        foreach (var svg in Tags(html, "svg"))
        {
            (Attribute(svg, "aria-hidden") == "true" || (Attribute(svg, "role") == "img" && Attribute(svg, "aria-label") is not null))
                .ShouldBeTrue(svg);
        }
    }

    [Fact]
    public async Task The_about_page_has_the_sections_the_footer_links_to()
    {
        var html = await RenderPage("about");
        var footer = await StaticRender.Html<SiteFooter>();

        foreach (var fragment in Hrefs(footer).Where(h => h.StartsWith("about#", StringComparison.Ordinal)).Select(WebSource.Fragment))
        {
            html.ShouldContain($"id=\"{fragment}\"");
        }
    }

    [Fact]
    public async Task The_lost_page_has_worried_pete_and_a_way_back()
    {
        var html = await StaticRender.Html<LostPage>();

        Tags(html, "h1").Count.ShouldBe(1);
        var pete = Tags(html, "svg").Single(tag => Classes(tag).Contains("bot"));
        Classes(pete).ShouldContain("bot-pete");
        Classes(pete).ShouldContain("mood-worried");
        Hrefs(html).ShouldBe(["", "chart"]);
        Hrefs(html).ShouldAllBe(href => WebSource.IsRoutable(href));
    }

    [Fact]
    public async Task The_router_shows_the_lost_page_for_unknown_addresses()
    {
        var app = WebSource.Razor("App.razor");
        var notFound = Regex.Match(app, "<NotFound>(.*)</NotFound>", RegexOptions.Singleline);

        notFound.Success.ShouldBeTrue();
        notFound.Groups[1].Value.ShouldContain("<LostPage />");
        (await StaticRender.Html<LostPage>()).ShouldContain("doesn't exist", Case.Sensitive);
    }

    private static async Task<string> RenderPage(string path)
    {
        await using var render = new StaticRender(path);
        return await render.Render(WebSource.PageFor("/" + path));
    }

    private static string DocNav(string html)
    {
        var match = Regex.Match(html, @"<nav class=""doc-nav""[^>]*>.*?</nav>", RegexOptions.Singleline);
        match.Success.ShouldBeTrue("the page should include LegalNav");
        return match.Value;
    }
}

public sealed class LegalNavTests
{
    [Fact]
    public async Task Lists_the_five_pages_in_order_and_is_a_labelled_landmark()
    {
        await using var render = new StaticRender("privacy");
        var html = await render.Render<LegalNav>();

        Attribute(Tags(html, "nav").Single(), "aria-label").ShouldBe("Info and legal pages");
        Hrefs(html).ShouldBe(["about", "contact", "terms", "privacy", "disclaimer"]);
        html.ShouldNotContain("Last updated");
    }

    [Fact]
    public async Task Marks_nothing_active_on_a_page_that_is_not_in_the_menu()
    {
        await using var render = new StaticRender("chart");
        var html = await render.Render<LegalNav>(("Updated", true));

        Tags(html, "a").ShouldAllBe(tag => !Classes(tag).Contains("active"));
        html.ShouldContain("Last updated");
    }

    [Fact]
    public void Every_info_page_includes_the_menu_and_legal_pages_show_the_date()
    {
        foreach (var page in new[] { "About", "Contact" })
        {
            var source = WebSource.Razor($"Pages/{page}.razor");
            source.ShouldContain("<LegalNav />", customMessage: page);
        }

        foreach (var page in new[] { "Terms", "Privacy", "Disclaimer" })
        {
            WebSource.Razor($"Pages/{page}.razor").ShouldContain("<LegalNav Updated=\"true\" />", customMessage: page);
        }
    }
}

public sealed class PageHeroTests
{
    [Fact]
    public async Task Shows_the_title_as_the_heading_and_leaves_out_what_was_not_given()
    {
        var html = await StaticRender.Html<PageHero>(("Title", "Market Maker"));

        Regex.Match(html, "<h1>(.*?)</h1>").Groups[1].Value.ShouldBe("Market Maker");
        Classes(Tags(html, "header").Single()).ShouldBe(["page-hero", "tone-sun"]);
        html.ShouldNotContain("class=\"lede\"");
        html.ShouldNotContain("page-hero-art");
    }

    [Fact]
    public async Task Lede_tone_and_art_are_drawn_with_the_art_hidden_from_screen_readers()
    {
        RenderFragment art = builder => builder.AddMarkupContent(0, "<span class=\"the-art\"></span>");
        var html = await StaticRender.Html<PageHero>(("Title", "About"), ("Lede", "Hello & welcome"), ("Tone", "sky"), ("Art", art));

        Classes(Tags(html, "header").Single()).ShouldContain("tone-sky");
        html.ShouldContain("<p class=\"lede\">Hello &amp; welcome</p>");
        var wrapper = Tags(html, "div").Single(tag => Classes(tag).Contains("page-hero-art"));
        Attribute(wrapper, "aria-hidden").ShouldBe("true");
        html.ShouldContain("the-art");
    }

    [Fact]
    public async Task The_title_is_text_not_markup()
    {
        var html = await StaticRender.Html<PageHero>(("Title", "<script>x</script>"));

        html.ShouldNotContain("<script>");
        html.ShouldContain("&lt;script&gt;");
    }
}

public sealed class SiteFooterTests
{
    [Fact]
    public async Task Links_to_the_games_the_account_and_every_legal_page()
    {
        var hrefs = Hrefs(await StaticRender.Html<SiteFooter>());

        hrefs.ShouldContain("chart");
        hrefs.ShouldContain("history");
        hrefs.ShouldContain("market-maker");
        hrefs.ShouldContain("leaderboard");
        hrefs.ShouldContain("account");
        hrefs.ShouldContain("me");
        hrefs.ShouldContain("terms");
        hrefs.ShouldContain("privacy");
        hrefs.ShouldContain("disclaimer");
        hrefs.Where(h => !h.StartsWith("http", StringComparison.Ordinal)).ShouldAllBe(h => WebSource.IsRoutable(h));
    }

    [Fact]
    public async Task All_four_townsfolk_stand_still_and_are_decorative()
    {
        var html = await StaticRender.Html<SiteFooter>();
        var bots = Tags(html, "svg").Where(tag => Classes(tag).Contains("bot")).ToList();

        bots.Count.ShouldBe(4);
        bots.ShouldAllBe(tag => Classes(tag).Contains("still"));
        bots.ShouldAllBe(tag => Attribute(tag, "aria-hidden") == "true");
        Enum.GetValues<BotKind>().ShouldAllBe(kind => bots.Any(tag => Classes(tag).Contains($"bot-{BotAvatar.Slug(kind)}")));
    }
}

public sealed class TownTests
{
    [Fact]
    public async Task Every_building_has_a_real_link_and_every_link_works()
    {
        var html = await StaticRender.Html<Town>();
        var spots = Regex.Match(html, @"<nav class=""town-spots""[^>]*>.*?</nav>", RegexOptions.Singleline).Value;

        Hrefs(spots).ShouldBe(["me", "chart", "history", "market-maker", "leaderboard"]);
        Hrefs(html).ShouldAllBe(h => WebSource.IsRoutable(h));
        Attribute(Tags(spots, "nav").Single(), "aria-label").ShouldBe("Places in town");
    }

    [Fact]
    public async Task The_scene_is_decoration_and_every_link_has_a_name()
    {
        var html = await StaticRender.Html<Town>();

        Attribute(Tags(html, "svg").First(), "aria-hidden").ShouldBe("true");
        foreach (Match link in Regex.Matches(html, "<a\\b[^>]*>(.*?)</a>", RegexOptions.Singleline))
        {
            Regex.Replace(link.Groups[1].Value, "<[^>]+>", "").Trim().ShouldNotBeEmpty(link.Value);
        }
    }

    [Fact]
    public async Task The_whole_cast_is_in_town()
    {
        var html = await StaticRender.Html<Town>();

        foreach (var kind in Enum.GetValues<BotKind>())
        {
            html.ShouldContain($"bot-{BotAvatar.Slug(kind)}");
        }

        foreach (var kind in new[] { BuildingKind.House, BuildingKind.Tower, BuildingKind.Museum, BuildingKind.Booth, BuildingKind.Board })
        {
            html.ShouldContain($"bld-{kind.ToString().ToLowerInvariant()}");
        }
    }
}

public sealed class BuildingTests
{
    [Fact]
    public async Task Every_kind_of_building_has_its_own_drawing()
    {
        var drawings = new Dictionary<BuildingKind, string>();
        foreach (var kind in Enum.GetValues<BuildingKind>())
        {
            var html = await StaticRender.Html<Building>(("Kind", kind), ("Size", 100.0));
            var inner = html[(html.IndexOf('>') + 1)..];
            drawings[kind] = inner;
        }

        drawings.Values.Distinct().Count().ShouldBe(drawings.Count, "a kind fell through to another kind's drawing");
    }

    [Theory]
    [InlineData(BuildingKind.House, "0 0 160 182", "182")]
    [InlineData(BuildingKind.Tower, "0 0 120 262", "262")]
    [InlineData(BuildingKind.Museum, "0 0 240 242", "100.83")]
    [InlineData(BuildingKind.Booth, "0 0 220 202", "91.82")]
    [InlineData(BuildingKind.Board, "0 0 152 172", "113.16")]
    [InlineData(BuildingKind.Post, "0 0 150 160", "106.67")]
    public async Task Size_keeps_the_drawing_in_proportion(BuildingKind kind, string viewBox, string expectedHeight)
    {
        var size = kind is BuildingKind.House or BuildingKind.Tower ? Canvas(viewBox).W : 100.0;
        var svg = Tags(await StaticRender.Html<Building>(("Kind", kind), ("Size", size)), "svg").Single();

        Attribute(svg, "viewBox").ShouldBe(viewBox);
        Attribute(svg, "width").ShouldBe(size.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Attribute(svg, "height").ShouldBe(expectedHeight);
        Attribute(svg, "aria-hidden").ShouldBe("true");
        Classes(svg).ShouldContain($"bld-{kind.ToString().ToLowerInvariant()}");
    }

    [Fact]
    public async Task Inside_the_town_it_takes_a_position_and_box_instead()
    {
        var svg = Tags(await StaticRender.Html<Building>(("Kind", BuildingKind.Booth), ("X", 690.0), ("Y", 184.5), ("Width", 220.0), ("Height", 202.0)), "svg").Single();

        (Attribute(svg, "x"), Attribute(svg, "y"), Attribute(svg, "width"), Attribute(svg, "height")).ShouldBe(("690", "184.5", "220", "202"));
    }

    [Fact]
    public async Task Sizes_use_a_dot_even_where_the_language_uses_a_comma()
    {
        var before = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("fr-FR");
        try
        {
            var svg = Tags(await StaticRender.Html<Building>(("Kind", BuildingKind.Museum), ("Size", 34.0)), "svg").Single();
            Attribute(svg, "height").ShouldBe("34.28");
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = before;
        }
    }

    private static (double W, double H) Canvas(string viewBox)
    {
        var parts = viewBox.Split(' ');
        return (double.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture), double.Parse(parts[3], System.Globalization.CultureInfo.InvariantCulture));
    }
}
