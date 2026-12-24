using Tradeground.Contracts;
using Tradeground.Engine;
using Tradeground.Web.Components;
using Tradeground.Web.Services;

namespace Tradeground.Web.Tests;

public sealed class HistoryMarksTests
{
    private static HistoryFillView Fill(long sequence, int candle, Side side, long quantity, long price, bool byStop = false) =>
        new(sequence, candle, side, quantity, price, byStop);

    [Fact]
    public void Several_buys_on_one_candle_become_one_mark_at_their_unit_weighted_average()
    {
        var marks = HistoryMarks.FromFills([Fill(1, 31, Side.Buy, 10, 10_000), Fill(2, 31, Side.Buy, 30, 10_400)]);

        marks.ShouldHaveSingleItem().ShouldBe(new ChartMark(31, Side.Buy, 40, 10_300, ByStop: false));
    }

    [Fact]
    public void A_buy_and_a_sell_on_the_same_candle_stay_separate_marks_in_candle_order()
    {
        var marks = HistoryMarks.FromFills([Fill(3, 40, Side.Sell, 5, 11_000, byStop: true), Fill(1, 33, Side.Buy, 5, 10_000), Fill(2, 40, Side.Buy, 1, 10_900)]);

        marks.Select(m => (m.Candle, m.Letter)).ShouldBe([(33, "B"), (40, "B"), (40, "S")]);
        marks[^1].ByStop.ShouldBeTrue();
    }

    [Fact]
    public void Stop_levels_are_listed_once_each_highest_first()
    {
        var levels = HistoryMarks.StopLevels([new(1, 5, 9_500), new(2, 3, 9_800), new(3, 2, 9_500)]);

        levels.ShouldBe([9_800L, 9_500L]);
    }

    [Fact]
    public void The_chart_scale_includes_every_stop_fill_and_the_average_price()
    {
        var me = new HistoryMeView("Ada", false, 0, 10, 0, 0, 0, 10, 0, [], [new(1, 5, 8_000)], [], 10_250, [Fill(1, 30, Side.Buy, 10, 10_250)]);

        HistoryMarks.PricesToFit(me).ShouldBe([8_000L, 10_250L, 10_250L], ignoreOrder: true);
        HistoryMarks.PricesToFit(null).ShouldBeEmpty();
    }

    [Fact]
    public void Fills_read_as_plain_sentences_with_the_candle_counted_from_the_open()
    {
        HistoryMarks.Describe(Side.Buy, 10, 10_005, byStop: false).ShouldBe("Bought 10 at 100.05");
        HistoryMarks.Describe(Side.Sell, 1_200, 9_410, byStop: true).ShouldBe("Stop-loss sold 1,200 at 94.10");
        HistoryMarks.When(29, warmupCandles: 30).ShouldBe("before the first candle");
        HistoryMarks.When(30, warmupCandles: 30).ShouldBe("candle 1");
    }

    [Fact]
    public void The_price_against_your_average_is_only_shown_while_you_hold_units()
    {
        HistoryMarks.VersusAverage(10_500, 10_000).ShouldBe("+5.00% on your units");
        HistoryMarks.VersusAverage(10_500, null).ShouldBeNull();
    }
}

public sealed class ChartScaleTests
{
    [Fact]
    public void Prices_map_to_the_same_heights_as_the_candles_gridlines()
    {
        var scale = new ChartScale(Slots: 100, Min: 9_000, Max: 11_000);

        scale.PriceY(11_000).ShouldBe(8, 1e-9);
        scale.PriceY(9_000).ShouldBe(92, 1e-9);
        scale.PriceY(10_000).ShouldBe(50, 1e-9);
    }

    [Fact]
    public void Candles_sit_in_the_middle_of_their_slot_and_coordinates_are_written_as_svg_percentages()
    {
        var scale = new ChartScale(Slots: 80, Min: 0, Max: 1);

        scale.CandleX(0).ShouldBe(0.625, 1e-9);
        scale.SlotX(60).ShouldBe(75, 1e-9);
        ChartScale.Percent(37.5).ShouldBe("37.5%");
        ChartScale.Percent(100.0 / 3).ShouldBe("33.333%");
    }
}

public sealed class HistoryResultTests
{
    [Fact]
    public void Two_gains_grow_from_the_left_edge_and_the_bigger_fills_the_width()
    {
        var (zero, mine, hold) = HistoryResult.Bars(10m, 5m);

        zero.ShouldBe(0);
        mine.ShouldBe(new ResultBar(0, HistoryResult.Width, Gain: true));
        hold.Width.ShouldBe(HistoryResult.Width / 2, 1e-9);
    }

    [Fact]
    public void A_loss_moves_zero_to_the_middle_and_points_left()
    {
        var (zero, mine, hold) = HistoryResult.Bars(-4m, 2m);

        zero.ShouldBe(HistoryResult.Width / 2);
        mine.ShouldBe(new ResultBar(0, HistoryResult.Width / 2, Gain: false), "the bigger move reaches the edge");
        (hold.X, hold.Width, hold.Gain).ShouldBe((HistoryResult.Width / 2, HistoryResult.Width / 4, true));
    }

    [Fact]
    public void A_flat_result_still_draws_a_sliver_so_the_row_is_not_empty()
    {
        var (_, mine, _) = HistoryResult.Bars(0m, 0m);

        mine.Width.ShouldBe(1);
    }

    [Fact]
    public void The_finish_says_who_won_against_buy_and_hold_in_words()
    {
        HistoryResult.Gap(12.5m, 10m).ShouldBe("You beat buy-and-hold by 2.50 percentage points.");
        HistoryResult.Gap(-3m, 1.25m).ShouldBe("Buy-and-hold beat you by 4.25 percentage points.");
        HistoryResult.Gap(1m, 1m).ShouldBe("You matched buy-and-hold exactly.");
        HistoryResult.PercentChange(1_050_000, 1_000_000).ShouldBe(5m);
    }

    [Fact]
    public void A_solo_player_is_told_about_the_benchmark_and_a_racer_their_place()
    {
        var mine = new HistoryRankView(2, "Ada", false, 0, 0, 0, 0);

        HistoryResult.Headline(mine, players: 5, 3m, 1m).ShouldBe("You finished 2nd of 5");
        HistoryResult.Headline(mine, players: 1, 3m, 1m).ShouldBe("You beat buy-and-hold");
        HistoryResult.Headline(mine, players: 1, 1m, 3m).ShouldBe("Buy-and-hold won this time");
    }
}

public sealed class HistoryGuideTests
{
    [Fact]
    public void The_guide_opens_by_itself_on_the_setup_page_and_in_the_lobby_but_never_once_the_clock_runs()
    {
        HistoryGuide.OpensByItself(phase: null).ShouldBeTrue("the setup page, before any game exists");
        HistoryGuide.OpensByItself(HistoryPhase.Lobby).ShouldBeTrue();
        HistoryGuide.OpensByItself(HistoryPhase.Running).ShouldBeFalse("reading would eat a first-timer's trading time");
        HistoryGuide.OpensByItself(HistoryPhase.Finished).ShouldBeFalse();
    }
}
