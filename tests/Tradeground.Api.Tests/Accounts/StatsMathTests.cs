using Tradeground.Api.Accounts;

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
