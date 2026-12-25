using System.Text.RegularExpressions;
using Tradeground.Web.Components;
using Tradeground.Web.Services;
using Tradeground.Web.Tests.Support;

namespace Tradeground.Web.Tests;

public sealed class TownsfolkTests
{
    [Fact]
    public void Every_character_lives_in_town_exactly_once()
    {
        Townsfolk.All.Select(person => person.Kind).Order().ShouldBe(Enum.GetValues<BotKind>().Order());
        Townsfolk.All.Select(person => person.Name).Distinct().Count().ShouldBe(Townsfolk.All.Count);
    }

    [Fact]
    public void Every_character_is_found_by_their_own_name()
    {
        foreach (var person in Townsfolk.All)
        {
            Townsfolk.FromName(person.Name).ShouldBe(person.Kind, person.Name);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("You")]
    [InlineData("Holly")]
    [InlineData("holly holder")]
    [InlineData(" Holly Holder")]
    [InlineData("Holly Holder ")]
    [InlineData("TrendTom")]
    public void People_and_near_misses_are_not_characters(string? name)
    {
        Townsfolk.FromName(name).ShouldBeNull();
    }

    [Fact]
    public void Every_character_has_a_strategy_and_a_personality()
    {
        foreach (var person in Townsfolk.All)
        {
            person.Strategy.ShouldNotBeNullOrWhiteSpace(person.Name);
            person.Personality.ShouldNotBeNullOrWhiteSpace(person.Name);
        }
    }

    [Fact]
    public void Names_and_rules_match_the_computer_traders_in_the_game()
    {
        // The browser can't reference the game project, so the text is copied. This keeps the copy honest.
        var source = WebSource.Read("src", "Tradeground.Game", "History", "ComputerTraders.cs");
        var traders = Regex.Matches(source, @"new\(BotKind\.(\w+),\s*""([^""]+)"",\s*""([^""]+)""\)")
            .Select(match => (Kind: match.Groups[1].Value, Name: match.Groups[2].Value, Strategy: match.Groups[3].Value))
            .ToList();

        traders.Count.ShouldBe(Townsfolk.All.Count, "every computer trader in the game should be a townsperson");
        foreach (var person in Townsfolk.All)
        {
            var trader = traders.SingleOrDefault(t => t.Kind == person.Kind.ToString());
            trader.Name.ShouldBe(person.Name, $"{person.Kind}'s name");
            trader.Strategy.ShouldBe(person.Strategy, $"{person.Kind}'s strategy");
        }
    }

    [Fact]
    public void Every_character_has_its_own_css_slug_and_styles()
    {
        var css = WebSource.Read("src", "Tradeground.Web", "wwwroot", "css", "site.css");
        var slugs = Enum.GetValues<BotKind>().Select(BotAvatar.Slug).ToList();

        slugs.Distinct().Count().ShouldBe(slugs.Count, "two characters would share a look");
        foreach (var slug in slugs)
        {
            css.ShouldContain($".bot-{slug}", customMessage: $"site.css has no colours for .bot-{slug}");
        }
    }

    [Fact]
    public void Every_mood_other_than_idle_has_styles()
    {
        var css = WebSource.Read("src", "Tradeground.Web", "wwwroot", "css", "site.css");
        foreach (var mood in Enum.GetValues<BotMood>().Where(mood => mood != BotMood.Idle))
        {
            css.ShouldContain($".mood-{mood.ToString().ToLowerInvariant()}");
        }
    }
}
