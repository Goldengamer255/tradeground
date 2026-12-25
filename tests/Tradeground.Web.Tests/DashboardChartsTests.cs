using Tradeground.Contracts;
using Tradeground.Web.Services;

namespace Tradeground.Web.Tests;

public sealed class DashboardChartsTests
{
    [Fact]
    public void The_calendar_fills_every_day_from_monday_to_the_end_of_this_week()
    {
        var from = new DateOnly(2026, 2, 23); // A Monday
        var today = new DateOnly(2026, 3, 4); // The Wednesday of the next week
        ActivityDay[] days = [new(new DateOnly(2026, 2, 24), 4, 3), new(today, 1, 0)];

        var cells = DashboardCharts.Calendar(from, today, days);

        cells.Count.ShouldBe(14, "two whole weeks, including the days still to come this week");
        cells[1].ShouldBe(new DashboardCharts.CalendarCell(new DateOnly(2026, 2, 24), 0, 1, 4, 3, 4, false));
        cells[9].ShouldBe(new DashboardCharts.CalendarCell(today, 1, 2, 1, 0, 1, false));
        cells[0].Level.ShouldBe(0, "no calls that day");
        cells[10].Future.ShouldBeTrue("tomorrow");
        cells.Count(c => c.Future).ShouldBe(4);
    }

    [Theory]
    [InlineData(0, 10, 0)]
    [InlineData(1, 10, 1)] // Even a single call shows.
    [InlineData(3, 10, 2)]
    [InlineData(5, 10, 2)]
    [InlineData(6, 10, 3)]
    [InlineData(10, 10, 4)]
    [InlineData(1, 1, 4)]
    public void Squares_get_darker_in_quarter_steps_of_the_busiest_day(int calls, int busiest, int level)
    {
        DashboardCharts.Level(calls, busiest).ShouldBe(level);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(3, 2)]
    [InlineData(5, 2)]
    [InlineData(6, 3)]
    [InlineData(9, 3)]
    [InlineData(10, 4)]
    [InlineData(40, 4)]
    public void The_streak_lantern_burns_brighter_in_widening_steps(int streak, int level)
    {
        DashboardCharts.LanternLevel(streak).ShouldBe(level);
    }

    [Fact]
    public void The_lantern_note_celebrates_a_new_best_run_but_not_a_lucky_pair()
    {
        DashboardCharts.LanternNote(4, 4).ShouldContain("best run");
        DashboardCharts.LanternNote(2, 2).ShouldNotContain("best run", Case.Insensitive);
        DashboardCharts.LanternNote(0, 7).ShouldContain("out");
    }

    [Fact]
    public void Line_points_spread_across_the_chart_and_100_percent_is_at_the_top()
    {
        DashboardCharts.LineX(0, 5).ShouldBe(4m);
        DashboardCharts.LineX(4, 5).ShouldBe(96m);
        DashboardCharts.LineX(0, 1).ShouldBe(50m, "a single point sits in the middle");
        DashboardCharts.LineY(100).ShouldBe(DashboardCharts.LineTop);
        DashboardCharts.LineY(0).ShouldBe(DashboardCharts.LineBottom);
        DashboardCharts.LineY(150).ShouldBe(DashboardCharts.LineTop, "never drawn off the chart");
    }

    [Fact]
    public void The_return_scale_always_includes_zero_and_rounds_out_to_whole_percent()
    {
        var scale = DashboardCharts.ScaleFor([4.2m, 12.5m]);

        scale.ShouldBe(new DashboardCharts.ReturnScale(0, 13));
        scale.X(0).ShouldBe(3m);
        scale.X(13).ShouldBe(97m);
        DashboardCharts.ScaleFor([-20m, 10m]).ShouldBe(new DashboardCharts.ReturnScale(-20, 10));
        DashboardCharts.ScaleFor([0m, 0m]).ShouldBe(new DashboardCharts.ReturnScale(-1, 1), "all break-even still draws a strip");
    }

    [Theory]
    [InlineData(37.5, "37.5%")]
    [InlineData(50, "50%")]
    [InlineData(33.3333, "33.33%")]
    public void Svg_percentages_always_use_a_dot(decimal value, string expected)
    {
        DashboardCharts.Pct(value).ShouldBe(expected);
    }

    [Theory]
    [InlineData(-12, "−12%")]
    [InlineData(8, "+8%")]
    [InlineData(0, "0%")]
    public void Axis_ticks_are_whole_signed_percentages(decimal value, string expected)
    {
        DashboardCharts.WholePercent(value).ShouldBe(expected);
    }
}
