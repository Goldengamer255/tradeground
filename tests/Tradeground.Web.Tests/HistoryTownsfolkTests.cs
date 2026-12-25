using Tradeground.Contracts;
using Tradeground.Web.Services;

namespace Tradeground.Web.Tests;

public sealed class HistoryTownsfolkTests
{
    private static Direction CallOf(IReadOnlyList<TownsfolkCall> calls, BotKind kind) => calls.Single(c => c.Kind == kind).Call;

    [Fact]
    public void A_traders_mood_follows_their_profit_and_the_winner_celebrates()
    {
        HistoryTownsfolk.MoodOf(120).ShouldBe(BotMood.Happy);
        HistoryTownsfolk.MoodOf(-5).ShouldBe(BotMood.Worried);
        HistoryTownsfolk.MoodOf(0).ShouldBe(BotMood.Idle);
        HistoryTownsfolk.MoodOf(-5, wonTheGame: true).ShouldBe(BotMood.Celebrating);
    }

    [Fact]
    public void A_steady_climb_makes_tom_and_pete_say_up_and_dana_say_down()
    {
        var climb = Enumerable.Range(0, 30).Select(i => 10_000L + (i * 10)).ToList();

        var calls = HistoryTownsfolk.CallsOn(climb);

        CallOf(calls, BotKind.HollyHolder).ShouldBe(Direction.Up);
        CallOf(calls, BotKind.TrendTom).ShouldBe(Direction.Up, "the price is above its 10-candle average");
        CallOf(calls, BotKind.PanicPete).ShouldBe(Direction.Up, "three rises in a row");
        CallOf(calls, BotKind.DipDana).ShouldBe(Direction.Down, "it's at the top of its recent range");
    }

    [Fact]
    public void A_steady_fall_makes_tom_and_pete_say_down_and_dana_buy_the_dip()
    {
        var fall = Enumerable.Range(0, 30).Select(i => 10_000L - (i * 10)).ToList();

        var calls = HistoryTownsfolk.CallsOn(fall);

        CallOf(calls, BotKind.HollyHolder).ShouldBe(Direction.Up, "Holly always holds");
        CallOf(calls, BotKind.TrendTom).ShouldBe(Direction.Down);
        CallOf(calls, BotKind.PanicPete).ShouldBe(Direction.Down);
        CallOf(calls, BotKind.DipDana).ShouldBe(Direction.Up);
    }

    [Fact]
    public void Each_call_names_the_trader_the_way_the_rest_of_the_site_does()
    {
        var calls = HistoryTownsfolk.CallsOn(Enumerable.Range(0, 30).Select(i => 10_000L + i).ToList());

        calls.ShouldAllBe(c => Townsfolk.FromName(c.Name) == c.Kind);
    }

    [Fact]
    public void Too_short_a_chart_gives_no_calls()
    {
        HistoryTownsfolk.CallsOn([10_000, 10_010, 10_020]).ShouldBeEmpty();
    }
}
