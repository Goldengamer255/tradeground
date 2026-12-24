using System.Globalization;

namespace Tradeground.Web.Services;

/// <summary>
/// How Trade Through History writes numbers. Prices and money arrive as whole cents (10000 = 100.00);
/// they're turned into text only here, at the edge, so no rounding ever touches the game itself.
/// </summary>
public static class HistoryFormat
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    /// <summary>10005 -> "100.05"; 123456789 -> "1,234,567.89".</summary>
    public static string Money(long cents)
    {
        var text = (Math.Abs(cents) / 100m).ToString("N2", Invariant);
        return cents < 0 ? Format.Minus + text : text;
    }

    /// <summary>Always shows the sign: "+12.50", "−3.00", "0.00".</summary>
    public static string SignedMoney(long cents) => cents > 0 ? "+" + Money(cents) : Money(cents);

    /// <summary>Change from <paramref name="start"/> to <paramref name="now"/> as a signed percentage: "+4.20%".</summary>
    public static string Change(long now, long start) =>
        start == 0 ? "0.00%" : Format.Percent(Math.Round((now - start) * 100m / start, 2));

    /// <summary>
    /// What a player typed as a price ("99.5", "100") in whole cents, or null if it isn't a positive
    /// number with at most two decimals. Prices are never rounded silently.
    /// </summary>
    public static long? ParsePrice(string? text)
    {
        if (!decimal.TryParse(text?.Trim(), NumberStyles.Number, Invariant, out var value) || value <= 0)
        {
            return null;
        }

        var cents = value * 100m;
        return cents == decimal.Truncate(cents) && cents <= long.MaxValue ? (long)cents : null;
    }

    /// <summary>Time left as a clock: 65,400 ms -> "1:06" (rounded up, so "0:00" only when it's over).</summary>
    public static string Clock(long milliseconds)
    {
        var seconds = (long)Math.Ceiling(Math.Max(0, milliseconds) / 1000d);
        return $"{seconds / 60}:{seconds % 60:00}";
    }

    /// <summary>"1st", "2nd", "3rd", "4th", "11th", "22nd".</summary>
    public static string Ordinal(int n)
    {
        var suffix = (n % 100) is 11 or 12 or 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" };
        return n.ToString(Invariant) + suffix;
    }

    /// <summary>"15 Feb 2020". Dates of the reveal, always in UTC so everyone sees the same day.</summary>
    public static string Day(DateTimeOffset when) => when.UtcDateTime.ToString("d MMM yyyy", Invariant);

    /// <summary>"1d" -> "daily candles", "1w" -> "weekly candles".</summary>
    public static string Candles(string timeframe) => timeframe switch
    {
        "1d" => "daily candles",
        "1w" => "weekly candles",
        _ => $"{timeframe} candles",
    };
}
