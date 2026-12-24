using Tradeground.Contracts;
using Tradeground.Engine;

namespace Tradeground.Web.Services;

/// <summary>A B or S on the chart: everything one side of the player's trading did on one candle.</summary>
public sealed record ChartMark(int Candle, Side Side, long Quantity, long Price, bool ByStop)
{
    public string Letter => Side == Side.Buy ? "B" : "S";
}

/// <summary>
/// Turns the player's own fills into what the chart draws. Pure functions, so they are unit tested
/// without a browser.
/// </summary>
public static class HistoryMarks
{
    /// <summary>
    /// One mark per candle and side. Three buys on the same candle would be three letters on top of
    /// each other, so they become one, at their average price (weighted by units, like a real fill report).
    /// </summary>
    public static IReadOnlyList<ChartMark> FromFills(IEnumerable<HistoryFillView> fills) =>
        fills
            .GroupBy(f => (f.Candle, f.Side))
            .Select(g =>
            {
                var units = g.Sum(f => f.Quantity);
                var average = g.Sum(f => f.Price * f.Quantity) / units;
                return new ChartMark(g.Key.Candle, g.Key.Side, units, average, g.Any(f => f.ByStop));
            })
            .OrderBy(m => m.Candle)
            .ThenBy(m => m.Side)
            .ToList();

    /// <summary>Each stop-loss price once, highest first (the one that would fire first).</summary>
    public static IReadOnlyList<long> StopLevels(IEnumerable<HistoryStopView> stops) =>
        stops.Select(s => s.StopPrice).Distinct().OrderByDescending(p => p).ToList();

    /// <summary>Every price the chart must fit so none of the lines or marks fall off it.</summary>
    public static IReadOnlyList<long> PricesToFit(HistoryMeView? me)
    {
        if (me is null)
        {
            return [];
        }

        var prices = me.Stops.Select(s => s.StopPrice).Concat(me.Fills.Select(f => f.Price)).ToList();
        if (me.AverageCost is { } average)
        {
            prices.Add(average);
        }

        return prices;
    }

    /// <summary>What a fill was, in words: "Bought 10 at 100.05", "Stop-loss sold 10 at 94.10".</summary>
    public static string Describe(Side side, long quantity, long price, bool byStop) =>
        $"{(byStop ? "Stop-loss sold" : side == Side.Buy ? "Bought" : "Sold")} {Format.Number(quantity)} at {HistoryFormat.Money(price)}";

    /// <summary>
    /// When a fill happened, counted the way the player sees the clock: "before the first candle" for a
    /// trade at the open, then "candle 1", "candle 2" and so on.
    /// </summary>
    public static string When(int candleIndex, int warmupCandles) =>
        candleIndex < warmupCandles ? "before the first candle" : $"candle {candleIndex - warmupCandles + 1}";

    /// <summary>
    /// How the price compares with what the player paid: "+2.10% on your units". Null when they hold
    /// nothing, because then there is no "paid" to compare with.
    /// </summary>
    public static string? VersusAverage(long price, long? averageCost) =>
        averageCost is { } average and > 0 ? $"{HistoryFormat.Change(price, average)} on your units" : null;
}
