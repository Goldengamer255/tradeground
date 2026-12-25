using System.Globalization;
using Tradeground.Web.Components;
using Tradeground.Web.Services;
using Tradeground.Web.Tests.Support;
using static Tradeground.Web.Tests.Support.StaticRender;

namespace Tradeground.Web.Tests;

public sealed class BotAvatarTests
{
    [Fact]
    public async Task A_label_makes_it_a_named_image()
    {
        var svg = Tags(await Html<BotAvatar>(("Kind", BotKind.HollyHolder), ("Label", "Holly Holder")), "svg").Single();

        Attribute(svg, "role").ShouldBe("img");
        Attribute(svg, "aria-label").ShouldBe("Holly Holder");
        Attribute(svg, "aria-hidden").ShouldBeNull();
        Attribute(svg, "focusable").ShouldBe("false");
    }

    [Fact]
    public async Task Without_a_label_it_is_hidden_from_screen_readers()
    {
        var svg = Tags(await Html<BotAvatar>(("Kind", BotKind.TrendTom)), "svg").Single();

        Attribute(svg, "aria-hidden").ShouldBe("true");
        Attribute(svg, "role").ShouldBeNull();
        Attribute(svg, "aria-label").ShouldBeNull();
    }

    [Fact]
    public async Task Still_stops_the_animations_and_is_off_by_default()
    {
        var still = Tags(await Html<BotAvatar>(("Kind", BotKind.PanicPete), ("Still", true)), "svg").Single();
        var lively = Tags(await Html<BotAvatar>(("Kind", BotKind.PanicPete)), "svg").Single();

        Classes(still).ShouldContain("still");
        Classes(lively).ShouldNotContain("still");
    }

    [Fact]
    public async Task No_character_draws_nothing()
    {
        (await Html<BotAvatar>(("Kind", null), ("Label", "Someone"))).Trim().ShouldBeEmpty();
        (await Html<BotAvatar>(("Kind", Townsfolk.FromName("A real person")))).Trim().ShouldBeEmpty();
    }

    [Fact]
    public async Task Size_sets_width_and_height_and_extra_classes_are_kept()
    {
        var svg = Tags(await Html<BotAvatar>(("Kind", BotKind.DipDana), ("Size", 120), ("Class", "lost-pete")), "svg").Single();
        var standard = Tags(await Html<BotAvatar>(("Kind", BotKind.DipDana)), "svg").Single();

        (Attribute(svg, "width"), Attribute(svg, "height")).ShouldBe(("120", "120"));
        (Attribute(standard, "width"), Attribute(standard, "height")).ShouldBe(("48", "48"));
        Classes(svg).ShouldContain("lost-pete");
    }

    public static TheoryData<BotKind, BotMood> EveryLook()
    {
        var looks = new TheoryData<BotKind, BotMood>();
        foreach (var kind in Enum.GetValues<BotKind>())
        {
            foreach (var mood in Enum.GetValues<BotMood>())
            {
                looks.Add(kind, mood);
            }
        }

        return looks;
    }

    [Theory]
    [MemberData(nameof(EveryLook))]
    public async Task Every_character_and_mood_draws_with_classes_and_no_inline_styles(BotKind kind, BotMood mood)
    {
        var html = await Html<BotAvatar>(("Kind", kind), ("Mood", mood));
        var svg = Tags(html, "svg").Single();

        Classes(svg).ShouldBe(["bot", $"bot-{BotAvatar.Slug(kind)}", $"mood-{mood.ToString().ToLowerInvariant()}"], ignoreOrder: true);
        html.ShouldNotContain("style=", customMessage: "the security policy forbids inline styles");
        Tags(html, "path").Count.ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task Each_character_is_drawn_differently()
    {
        var drawings = new List<string>();
        foreach (var kind in Enum.GetValues<BotKind>())
        {
            var html = await Html<BotAvatar>(("Kind", kind));
            drawings.Add(html.Replace($"bot-{BotAvatar.Slug(kind)}", "", StringComparison.Ordinal));
        }

        drawings.Distinct().Count().ShouldBe(drawings.Count);
    }

    [Fact]
    public async Task Svg_numbers_use_a_dot_even_where_the_language_uses_a_comma()
    {
        // Trend Tom looks right, so his pupils sit at x = 26.6; in German that would print as "26,6".
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("de-DE");
        try
        {
            var html = await Html<BotAvatar>(("Kind", BotKind.TrendTom));
            var pupils = Tags(html, "circle").Where(tag => Classes(tag).Contains("bot-pupil")).ToList();

            pupils.Count.ShouldBe(2);
            pupils.Select(tag => Attribute(tag, "cx")).ShouldBe(["26.6", "40.6"]);
            html.ShouldNotContain(",6\"");
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }
}
