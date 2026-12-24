using System.Globalization;
using Tradeground.Game.Charts;

namespace Tradeground.Game.History;

/// <summary>
/// Players never see a scenario's real prices while they play: Bitcoin at 64,000 or the euro at 1.08
/// would give the market away. Every price is shown as an index where the price when trading starts
/// is exactly 100.00, stored as whole cents (10000), like all money in Tradeground.
/// </summary>
public static class PriceIndex
{
    /// <summary>100.00 in cents: the price every game starts at.</summary>
    public const long Start = 10_000;

    /// <summary>
    /// Rebases one real price: price x 10000 / startPrice, rounded to the nearest whole cent, with
    /// halves rounded up. Done in integers: (2 x price x 10000 + startPrice) / (2 x startPrice) is
    /// "add a half, then round down", so no floating point is involved. Rounding never reorders two
    /// prices, so a valid candle stays valid.
    /// </summary>
    public static long Rebase(long price, long startPrice)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(price);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(startPrice);
        return checked(((2 * price * Start) + startPrice) / (2 * startPrice));
    }

    public static Candle Rebase(Candle candle, long startPrice) => candle with
    {
        Open = Rebase(candle.Open, startPrice),
        High = Rebase(candle.High, startPrice),
        Low = Rebase(candle.Low, startPrice),
        Close = Rebase(candle.Close, startPrice),
    };

    /// <summary>Cents as a number with two decimals: 9950 -> "99.50", 123456789 -> "1,234,567.89".</summary>
    public static string Format(long cents) => (cents / 100m).ToString("N2", CultureInfo.InvariantCulture);

    /// <summary>A real quote back as text: 6425017 with 2 decimals -> "64,250.17".</summary>
    public static string FormatQuote(long ticks, int decimals) =>
        (ticks / (decimal)Math.Pow(10, decimals)).ToString($"N{decimals}", CultureInfo.InvariantCulture);
}
