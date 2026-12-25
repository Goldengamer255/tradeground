using Tradeground.Contracts;

namespace Tradeground.Web.Services;

/// <summary>What one of the townsfolk would call on an Up or Down chart, and why, in plain words.</summary>
public sealed record TownsfolkCall(string Kind, string Name, Direction Call, string Reason);

/// <summary>
/// The four computer traders from Trade Through History (Holly Holder, Trend Tom, Panic Pete, Dip Dana)
/// are the townsfolk of the whole site. This class is everything the pages need to know about them:
/// which character a standing belongs to, how they feel about their result, and what each one's simple
/// rule would say about an Up or Down chart. Pure functions with no browser or network, so it is unit tested.
/// </summary>
public static class Townsfolk
{
    /// <summary>
    /// The character id for a trader's display name ("Trend Tom" is "tom"), or null for a person.
    /// The ids are the ones the BotAvatar character component expects.
    /// </summary>
    public static string? KindOf(string name) => name switch
    {
        "Holly Holder" => "holly",
        "Trend Tom" => "tom",
        "Panic Pete" => "pete",
        "Dip Dana" => "dana",
        _ => null,
    };

    /// <summary>
    /// How a trader looks right now: celebrating when they are in first place at the finish, happy when
    /// they are up, worried when they are down, otherwise idle (calm).
    /// </summary>
    public static string MoodOf(long profitAndLoss, bool wonTheGame = false) =>
        wonTheGame ? "celebrating" : profitAndLoss > 0 ? "happy" : profitAndLoss < 0 ? "worried" : "idle";

    /// <summary>
    /// Each trader's rule from Trade Through History, applied to the candles a player can see before
    /// calling. A call has to be up or down, so "would buy" reads as up and "would stay out or sell" as
    /// down. The rules are simplified to work at any zoom level (a 5% fall is huge on a 5-minute chart,
    /// tiny on a weekly one), and the reason says exactly what each one looked at, so a player can check.
    /// </summary>
    /// <param name="closes">The closing prices of the visible history, oldest first.</param>
    public static IReadOnlyList<TownsfolkCall> CallsOn(IReadOnlyList<long> closes)
    {
        if (closes.Count < 4)
        {
            return [];
        }

        var last = closes[^1];

        // Holly buys at the start and never sells: she always thinks it's going up.
        var holly = new TownsfolkCall("holly", "Holly Holder", Direction.Up, "She always says up: she buys and holds, whatever the chart does.");

        // Tom follows the trend: above the average of the last 10 closes means up.
        var window = closes.TakeLast(10).ToList();
        var average = window.Average(c => (double)c);
        var tom = last > average
            ? new TownsfolkCall("tom", "Trend Tom", Direction.Up, $"The price is above its {window.Count}-candle average, so the trend is up.")
            : new TownsfolkCall("tom", "Trend Tom", Direction.Down, $"The price is below its {window.Count}-candle average, so the trend is down.");

        // Pete only jumps in after three rises in a row; anything else makes him nervous.
        var threeRises = closes[^1] > closes[^2] && closes[^2] > closes[^3] && closes[^3] > closes[^4];
        var pete = threeRises
            ? new TownsfolkCall("pete", "Panic Pete", Direction.Up, "Three rises in a row: he jumps in.")
            : new TownsfolkCall("pete", "Panic Pete", Direction.Down, "No three rises in a row, so he stays nervous.");

        // Dana buys dips: low in the recent range means a bargain, high means time to sell.
        var recent = closes.TakeLast(20).ToList();
        var (low, high) = (recent.Min(), recent.Max());
        var inLowerHalf = high > low && last - low < (high - low) / 2.0;
        var dana = inLowerHalf
            ? new TownsfolkCall("dana", "Dip Dana", Direction.Up, $"It's in the lower half of its last {recent.Count} candles: a dip to buy.")
            : new TownsfolkCall("dana", "Dip Dana", Direction.Down, $"It's in the upper half of its last {recent.Count} candles: time to sell.");

        return [holly, tom, pete, dana];
    }
}
