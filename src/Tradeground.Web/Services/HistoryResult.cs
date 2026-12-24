using Tradeground.Contracts;

namespace Tradeground.Web.Services;

/// <summary>One bar of the finish's "you against buy-and-hold" chart, in a 0 to 200 wide drawing.</summary>
public sealed record ResultBar(double X, double Width, bool Gain);

/// <summary>
/// The two bars at the end of a game: your return and buy-and-hold's, drawn from a shared zero line so
/// a loss points left and a gain right. Pure arithmetic, so it is unit tested.
/// </summary>
public static class HistoryResult
{
    /// <summary>The drawing is 200 units wide (an SVG viewBox), stretched to fit the card.</summary>
    public const double Width = 200;

    /// <summary>
    /// Where zero sits and the two bars. When both returns are gains, zero is the left edge and the
    /// bigger bar fills the width; when either is a loss, zero moves to the middle.
    /// </summary>
    public static (double Zero, ResultBar Mine, ResultBar Hold) Bars(decimal minePercent, decimal holdPercent)
    {
        var anyLoss = minePercent < 0 || holdPercent < 0;
        var zero = anyLoss ? Width / 2 : 0;
        var room = anyLoss ? Width / 2 : Width;

        // At least half a percent of scale, so two tiny returns don't look enormous.
        var biggest = Math.Max(0.5, (double)Math.Max(Math.Abs(minePercent), Math.Abs(holdPercent)));

        ResultBar Bar(decimal percent)
        {
            var length = Math.Max(1, (double)Math.Abs(percent) / biggest * room);
            return percent >= 0 ? new ResultBar(zero, length, true) : new ResultBar(zero - length, length, false);
        }

        return (zero, Bar(minePercent), Bar(holdPercent));
    }

    /// <summary>A value's change from the starting money, as a percentage with two decimals.</summary>
    public static decimal PercentChange(long value, long start) =>
        start == 0 ? 0 : Math.Round((value - start) * 100m / start, 2);

    /// <summary>The one-line answer to "did I beat simply buying and holding?".</summary>
    public static string Gap(decimal minePercent, decimal holdPercent)
    {
        var gap = minePercent - holdPercent;
        return gap > 0 ? $"You beat buy-and-hold by {gap:0.00} percentage points."
            : gap < 0 ? $"Buy-and-hold beat you by {-gap:0.00} percentage points."
            : "You matched buy-and-hold exactly.";
    }

    /// <summary>The finish's headline: your place when there was someone to race, otherwise the benchmark.</summary>
    public static string Headline(HistoryRankView? mine, int players, decimal minePercent, decimal holdPercent) =>
        mine is not null && players > 1
            ? $"You finished {HistoryFormat.Ordinal(mine.Rank)} of {players}"
            : minePercent > holdPercent ? "You beat buy-and-hold"
            : minePercent < holdPercent ? "Buy-and-hold won this time"
            : "A dead heat with buy-and-hold";
}
