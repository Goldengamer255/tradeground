using Tradeground.Contracts;
using Tradeground.Web.Services;

namespace Tradeground.Web.Tests;

public sealed class TownsfolkTests
{
    private static Direction CallOf(IReadOnlyList<TownsfolkCall> calls, string kind) => calls.Single(c => c.Kind == kind).Call;

    [Fact]
    public void Each_computer_trader_name_maps_to_its_character_and_people_map_to_none()
    {
        Townsfolk.KindOf("Holly Holder").ShouldBe("holly");
        Townsfolk.KindOf("Trend Tom").ShouldBe("tom");
        Townsfolk.KindOf("Panic Pete").ShouldBe("pete");
        Townsfolk.KindOf("Dip Dana").ShouldBe("dana");
        Townsfolk.KindOf("Ada").ShouldBeNull();
    }

    [Fact]
    public void A_traders_mood_follows_their_profit_and_the_winner_celebrates()
    {
        Townsfolk.MoodOf(120).ShouldBe("happy");
        Townsfolk.MoodOf(-5).ShouldBe("worried");
        Townsfolk.MoodOf(0).ShouldBe("idle");
        Townsfolk.MoodOf(-5, wonTheGame: true).ShouldBe("celebrating");
    }

    [Fact]
    public void A_steady_climb_makes_tom_and_pete_say_up_and_dana_say_down()
    {
        var climb = Enumerable.Range(0, 30).Select(i => 10_000L + (i * 10)).ToList();

        var calls = Townsfolk.CallsOn(climb);

        CallOf(calls, "holly").ShouldBe(Direction.Up);
        CallOf(calls, "tom").ShouldBe(Direction.Up, "the price is above its 10-candle average");
        CallOf(calls, "pete").ShouldBe(Direction.Up, "three rises in a row");
        CallOf(calls, "dana").ShouldBe(Direction.Down, "it's at the top of its recent range");
    }

    [Fact]
    public void A_steady_fall_makes_tom_and_pete_say_down_and_dana_buy_the_dip()
    {
        var fall = Enumerable.Range(0, 30).Select(i => 10_000L - (i * 10)).ToList();

        var calls = Townsfolk.CallsOn(fall);

        CallOf(calls, "holly").ShouldBe(Direction.Up, "Holly always holds");
        CallOf(calls, "tom").ShouldBe(Direction.Down);
        CallOf(calls, "pete").ShouldBe(Direction.Down);
        CallOf(calls, "dana").ShouldBe(Direction.Up);
    }

    [Fact]
    public void Too_short_a_chart_gives_no_calls()
    {
        Townsfolk.CallsOn([10_000, 10_010, 10_020]).ShouldBeEmpty();
    }
}
