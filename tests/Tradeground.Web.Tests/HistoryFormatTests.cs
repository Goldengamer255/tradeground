using Tradeground.Web.Services;

namespace Tradeground.Web.Tests;

public sealed class HistoryFormatTests
{
    [Theory]
    [InlineData(10_005, "100.05")]
    [InlineData(123_456_789, "1,234,567.89")]
    [InlineData(-250, "−2.50")]
    [InlineData(0, "0.00")]
    public void Money_is_shown_in_credits_with_two_decimals(long cents, string expected)
    {
        HistoryFormat.Money(cents).ShouldBe(expected);
    }

    [Fact]
    public void Signed_money_and_changes_always_show_their_sign()
    {
        HistoryFormat.SignedMoney(1_250).ShouldBe("+12.50");
        HistoryFormat.SignedMoney(-300).ShouldBe("−3.00");
        HistoryFormat.Change(10_420, 10_000).ShouldBe("+4.20%");
        HistoryFormat.Change(9_000, 10_000).ShouldBe("−10.00%");
    }

    [Theory]
    [InlineData("99.5", 9_950L)]
    [InlineData(" 100 ", 10_000L)]
    [InlineData("0.01", 1L)]
    [InlineData("99.555", null)]
    [InlineData("0", null)]
    [InlineData("-5", null)]
    [InlineData("abc", null)]
    [InlineData(null, null)]
    public void Typed_prices_become_whole_cents_and_are_never_rounded(string? text, long? expected)
    {
        HistoryFormat.ParsePrice(text).ShouldBe(expected);
    }

    [Theory]
    [InlineData(65_400, "1:06")]
    [InlineData(120_000, "2:00")]
    [InlineData(1, "0:01")]
    [InlineData(0, "0:00")]
    [InlineData(-50, "0:00")]
    public void The_clock_rounds_up_so_it_only_shows_zero_when_time_is_up(long milliseconds, string expected)
    {
        HistoryFormat.Clock(milliseconds).ShouldBe(expected);
    }

    [Theory]
    [InlineData(1, "1st")]
    [InlineData(2, "2nd")]
    [InlineData(3, "3rd")]
    [InlineData(4, "4th")]
    [InlineData(11, "11th")]
    [InlineData(22, "22nd")]
    public void Places_read_as_ordinals(int place, string expected)
    {
        HistoryFormat.Ordinal(place).ShouldBe(expected);
    }

    [Fact]
    public void Reveal_dates_and_timeframes_read_plainly()
    {
        HistoryFormat.Day(new DateTimeOffset(2020, 2, 15, 23, 0, 0, TimeSpan.FromHours(-5))).ShouldBe("16 Feb 2020", "dates are shown in UTC");
        HistoryFormat.Candles("1d").ShouldBe("daily candles");
        HistoryFormat.Candles("1w").ShouldBe("weekly candles");
    }
}
