using System.Globalization;

namespace Tradeground.Web.Components;

/// <summary>
/// Where things sit on a <see cref="CandleChart"/>, as percentages of its plot. The chart itself is an
/// SVG stretched to fit (so its candles fill any box); anything drawn on top that must keep its shape,
/// like a lettered marker or a text label, goes in a second, unstretched SVG and is positioned with
/// these percentages instead. SVG accepts "37.5%" as a coordinate, so no inline styles are needed.
/// </summary>
/// <param name="Slots">How many candle slots the chart's width holds.</param>
/// <param name="Min">The lowest price on the scale.</param>
/// <param name="Max">The highest price on the scale.</param>
public sealed record ChartScale(int Slots, double Min, double Max)
{
    // The highest price sits at the top gridline (8% down), the lowest at the bottom one (92%).
    private const double Top = 0.08;
    private const double Span = 0.84;

    /// <summary>The middle of a candle's slot, from the left edge.</summary>
    public double CandleX(int index) => (index + 0.5) * 100 / Slots;

    /// <summary>The left edge of a slot (where the "now" line and the hatched future start).</summary>
    public double SlotX(int slot) => slot * 100.0 / Slots;

    /// <summary>A price's height, from the top edge.</summary>
    public double PriceY(double price) => 100 * (Top + (Span * (Max - price) / (Max - Min)));

    /// <summary>A percentage written as an SVG coordinate: 37.5 -> "37.5%".</summary>
    public static string Percent(double value) => value.ToString("0.###", CultureInfo.InvariantCulture) + "%";
}
