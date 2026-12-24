namespace Tradeground.Game.History;

/// <summary>
/// What the units a player holds cost them, by the average-cost method: every buy adds its units and
/// what was paid; every sell takes units away at the average cost, so selling never changes the
/// average of what is left. The chart draws <see cref="AveragePrice"/> as "your average buy price",
/// the line the price has to stay above for the units you hold to be in profit.
/// </summary>
/// <remarks>
/// Kept as whole cents, like everything else in the game. This is the same method most brokers show
/// as "average cost"; the other common one, first-in-first-out, gives the same answer until you
/// sell part of a position bought at different prices.
/// </remarks>
public readonly record struct CostBasis(long Units, long Cost)
{
    /// <summary>The average price paid for the units still held, rounded down to a cent; null when nothing is held.</summary>
    public long? AveragePrice => Units > 0 ? Cost / Units : null;

    public CostBasis Buy(long quantity, long price)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);
        return new CostBasis(Units + quantity, checked(Cost + (quantity * price)));
    }

    public CostBasis Sell(long quantity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);

        // The game is long-only, so a sell never exceeds what is held; selling everything resets to zero
        // (no leftover rounding crumbs that would give an "average" to nothing).
        if (quantity >= Units)
        {
            return default;
        }

        // The units that leave take their share of the cost with them: the cost of what remains is the
        // same fraction of the total as the units that remain.
        var remaining = Units - quantity;
        return new CostBasis(remaining, checked(Cost * remaining) / Units);
    }
}
