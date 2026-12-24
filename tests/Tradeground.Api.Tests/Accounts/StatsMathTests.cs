using Tradeground.Api.Accounts;
using Tradeground.Contracts;

namespace Tradeground.Api.Tests.Accounts;

public sealed class StatsMathTests
{
    [Fact]
    public void A_wrong_call_ends_a_streak_but_a_flat_one_does_not()
    {
        StatsMath.Streaks([true, true, null, true, false, true]).ShouldBe((1, 3));
    }

    [Fact]
    public void No_calls_means_no_streak()
    {
        StatsMath.Streaks([]).ShouldBe((0, 0));
        StatsMath.Streaks([false, null, false]).ShouldBe((0, 0));
    }

    [Fact]
    public void Percentages_are_of_the_starting_cash_and_exact_to_two_places()
    {
        StatsMath.Percent(1_250, 10_000).ShouldBe(12.50m);
        StatsMath.Percent(-1, 3).ShouldBe(-33.33m);
        StatsMath.Percent(5, 0).ShouldBe(0m, "no starting cash can't divide by zero");
    }

    [Fact]
    public void Rolling_accuracy_counts_full_blocks_of_decided_calls_and_skips_flats()
    {
        // 3 of the first 4 decided right, 1 of the next 4, and 2 left over that don't make a block.
        bool?[] calls = [true, null, true, false, true, false, null, false, true, false, true, true];

        StatsMath.RollingAccuracy(calls, blockSize: 4).ShouldBe([
            new AccuracyBlock(1, 4, 3, 75.00m),
            new AccuracyBlock(5, 8, 1, 25.00m),
        ]);
    }

    [Fact]
    public void Rolling_accuracy_is_empty_until_the_first_block_is_full()
    {
        StatsMath.RollingAccuracy([true, true, null], blockSize: 10).ShouldBeEmpty();
    }

    [Fact]
    public void A_day_streak_is_still_current_if_the_last_day_played_was_yesterday()
    {
        var today = new DateOnly(2026, 3, 4);
        DateOnly[] days = [new(2026, 2, 1), new(2026, 2, 2), new(2026, 2, 3), new(2026, 3, 2), new(2026, 3, 3)];

        StatsMath.DayStreaks(days, today).ShouldBe((2, 3));
        StatsMath.DayStreaks([.. days, today], today).ShouldBe((3, 3), "playing today extends it");
        StatsMath.DayStreaks(days, today.AddDays(1)).ShouldBe((0, 3), "a whole day missed ends it");
    }

    [Fact]
    public void Day_streaks_ignore_repeats_and_order()
    {
        DateOnly[] days = [new(2026, 1, 3), new(2026, 1, 1), new(2026, 1, 2), new(2026, 1, 2)];

        StatsMath.DayStreaks(days, new DateOnly(2026, 1, 3)).ShouldBe((3, 3));
        StatsMath.DayStreaks([], new DateOnly(2026, 1, 3)).ShouldBe((0, 0));
    }

    [Theory]
    [InlineData("2026-03-04", 12, "2025-12-15")] // A Wednesday: back to Monday, then 11 more weeks.
    [InlineData("2026-03-02", 12, "2025-12-15")] // A Monday: the same calendar.
    [InlineData("2026-03-08", 12, "2025-12-15")] // A Sunday ends the same week.
    [InlineData("2026-03-09", 1, "2026-03-09")] // One week starting today, a Monday.
    public void The_activity_calendar_starts_on_a_monday(string today, int weeks, string expected)
    {
        StatsMath.CalendarStart(DateOnly.Parse(today, System.Globalization.CultureInfo.InvariantCulture), weeks)
            .ShouldBe(DateOnly.Parse(expected, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData("Ana", true)]
    [InlineData("Ana Trades_2.0-x", true)]
    [InlineData("ab", false)]
    [InlineData("a23456789012345678901", false)]
    [InlineData(" Ana", false)]
    [InlineData("Ana ", false)]
    [InlineData("<script>", false)]
    [InlineData("Аna", false)] // The first letter is Cyrillic: looks identical, so it is refused.
    public void Display_names_are_short_plain_and_hard_to_fake(string name, bool valid)
    {
        DisplayNameValidator.IsValid(name).ShouldBe(valid);
    }
}
