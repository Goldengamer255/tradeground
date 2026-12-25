using System.Globalization;
using Tradeground.Contracts;

namespace Tradeground.Web.Services;

/// <summary>
/// The geometry and wording behind the dashboard's charts. Pure functions, so they are unit tested
/// without a browser.
/// </summary>
/// <remarks>
/// The charts are SVG drawn by Razor. The security policy forbids inline styles, so every position is an
/// SVG attribute. Horizontal positions are percentages of the chart's width ("37.5%"), which SVG accepts
/// when the drawing has no viewBox: the chart then stretches to any screen width while circles stay
/// round and text stays its real size. Heights are plain pixels.
/// </remarks>
public static class DashboardCharts
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    /// <summary>A number as an SVG percentage attribute: 37.5 -> "37.5%". Always a dot, never a comma.</summary>
    public static string Pct(decimal value) => Math.Round(value, 2).ToString("0.##", Invariant) + "%";

    /// <summary>A pixel position as an SVG attribute: 12.5 -> "12.5".</summary>
    public static string Px(decimal value) => Math.Round(value, 2).ToString("0.##", Invariant);

    /// <summary>A whole-number percentage with its sign, for axis ticks: -12 -> "−12%", 8 -> "+8%".</summary>
    public static string WholePercent(decimal value) =>
        (value > 0 ? "+" : value < 0 ? Format.Minus.ToString() : "") + Math.Abs(Math.Round(value, 0)).ToString("0", Invariant) + "%";

    /// <summary>"1h" -> "1 hour", as the Up or Down page names its timeframes.</summary>
    public static string TimeframeLabel(string id) => id switch
    {
        "1m" => "1 minute",
        "15m" => "15 minutes",
        "30m" => "30 minutes",
        "1h" => "1 hour",
        "4h" => "4 hours",
        _ => id,
    };

    /// <summary>"24 Dec, 14:05 UTC": short enough for a list row.</summary>
    public static string Short(DateTimeOffset when) => when.UtcDateTime.ToString("d MMM, HH:mm", Invariant) + " UTC";

    /// <summary>"24 Dec 2026".</summary>
    public static string Day(DateOnly day) => day.ToString("d MMM yyyy", Invariant);

    // ---------------------------------------------------------------- Streak lantern

    /// <summary>
    /// How brightly the lantern by the player's front door burns for a streak of right calls in a row:
    /// 0 unlit (no streak), 1 for 1 or 2, 2 for 3 to 5, 3 for 6 to 9 and 4 (blazing) for 10 or more.
    /// The steps get wider as they go up, because each extra right call in a row is harder than the last.
    /// </summary>
    public static int LanternLevel(int streak) => streak switch
    {
        <= 0 => 0,
        <= 2 => 1,
        <= 5 => 2,
        <= 9 => 3,
        _ => 4,
    };

    /// <summary>One short line under the lantern, saying what the flame means and what to do next.</summary>
    public static string LanternNote(int streak, int best)
    {
        // Never lit: "out" would suggest it had been.
        if (best <= 0)
        {
            return "Your first right call lights it.";
        }

        // A record is only worth celebrating once it's more than a lucky pair.
        if (streak >= 3 && streak >= best)
        {
            return "Your best run yet. The lantern has never burned this bright.";
        }

        return LanternLevel(streak) switch
        {
            0 => "The lantern is out. One right call lights it again.",
            1 => "A small flame. Each right call in a row makes it bigger.",
            2 => "Burning nicely. A wrong call puts it out, so take your time.",
            3 => "Burning bright. Ten right in a row and it blazes.",
            _ => "Blazing: ten or more right calls in a row.",
        };
    }

    // ---------------------------------------------------------------- Activity calendar

    /// <summary>One square of the activity calendar: column = week, row = day (Monday on top).</summary>
    /// <param name="Level">0 for no calls, then 1 to 4 from quiet to busiest. Picks the square's colour.</param>
    /// <param name="Future">A day after today in this week: drawn as nothing.</param>
    public sealed record CalendarCell(DateOnly Day, int Week, int Weekday, int Calls, int Right, int Level, bool Future);

    /// <summary>
    /// Every day from <paramref name="from"/> (a Monday) to the end of the week containing
    /// <paramref name="to"/>, with that day's calls. The server sends only days with calls; the gaps are
    /// filled in here.
    /// </summary>
    public static IReadOnlyList<CalendarCell> Calendar(DateOnly from, DateOnly to, IReadOnlyList<ActivityDay> days)
    {
        ArgumentNullException.ThrowIfNull(days);
        var byDay = days.ToDictionary(d => d.Day);
        var busiest = days.Count == 0 ? 0 : days.Max(d => d.Calls);
        var cells = new List<CalendarCell>();
        var weeks = (to.DayNumber - from.DayNumber) / 7 + 1;
        for (var i = 0; i < weeks * 7; i++)
        {
            var day = from.AddDays(i);
            var played = byDay.GetValueOrDefault(day);
            var calls = played?.Calls ?? 0;
            cells.Add(new CalendarCell(day, i / 7, i % 7, calls, played?.Right ?? 0, Level(calls, busiest), day > to));
        }

        return cells;
    }

    /// <summary>
    /// How dark a square is: the busiest day is 4, and every other day a quarter-step of it, rounded up
    /// so a single call still shows. Relative to the player's own busiest day, so a casual player's
    /// calendar isn't all pale.
    /// </summary>
    public static int Level(int calls, int busiest) =>
        calls <= 0 || busiest <= 0 ? 0 : Math.Clamp((4 * calls + busiest - 1) / busiest, 1, 4);

    // ---------------------------------------------------------------- Rolling accuracy line

    /// <summary>Plot area of the rolling accuracy chart, in pixels from the top.</summary>
    public const int LineTop = 24;

    public const int LineBottom = 164;

    public const int LineHeight = 196;

    /// <summary>
    /// Where point <paramref name="index"/> of <paramref name="count"/> sits across the chart, as a
    /// percentage. A small margin each side keeps the end dots and labels inside.
    /// </summary>
    public static decimal LineX(int index, int count) =>
        count <= 1 ? 50m : 4m + (92m * index / (count - 1));

    /// <summary>The pixel height of an accuracy (0 to 100) on the rolling chart: 100% at the top.</summary>
    public static decimal LineY(decimal accuracyPercent) =>
        LineBottom - ((LineBottom - LineTop) * Math.Clamp(accuracyPercent, 0m, 100m) / 100m);

    // ---------------------------------------------------------------- Returns vs buy and hold

    /// <summary>The range of the return strips: every value and zero, with a little room each side.</summary>
    public sealed record ReturnScale(decimal Min, decimal Max)
    {
        /// <summary>Where a return sits across a strip, as a percentage of its width (with 3% margins).</summary>
        public decimal X(decimal returnPercent) =>
            3m + (94m * (Math.Clamp(returnPercent, Min, Max) - Min) / (Max - Min));
    }

    /// <summary>
    /// One scale for every game, so the strips can be compared down the list. Always includes zero (the
    /// line between making and losing money) and rounds outwards to a whole number of percent.
    /// </summary>
    public static ReturnScale ScaleFor(IEnumerable<decimal> returns)
    {
        ArgumentNullException.ThrowIfNull(returns);
        var values = returns.Append(0m).ToList();
        var min = Math.Floor(values.Min());
        var max = Math.Ceiling(values.Max());
        if (min == max)
        {
            // Every game broke exactly even: still draw a sensible strip around zero.
            (min, max) = (min - 1, max + 1);
        }

        return new ReturnScale(min, max);
    }
}
