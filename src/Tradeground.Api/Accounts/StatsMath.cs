namespace Tradeground.Api.Accounts;

/// <summary>The arithmetic behind the profile page. Pure functions, so they are unit tested without a database.</summary>
public static class StatsMath
{
    /// <summary>
    /// Current and best run of right calls, from calls in the order they were made. Wrong ends a
    /// streak; flat (null) neither ends nor extends it, the same rule as during a run (ChartRun).
    /// </summary>
    public static (int Current, int Best) Streaks(IEnumerable<bool?> callsInOrder)
    {
        ArgumentNullException.ThrowIfNull(callsInOrder);
        int current = 0, best = 0;
        foreach (var correct in callsInOrder)
        {
            switch (correct)
            {
                case true:
                    current++;
                    best = Math.Max(best, current);
                    break;
                case false:
                    current = 0;
                    break;
            }
        }

        return (current, best);
    }

    /// <summary>
    /// A change as a percentage of the starting cash, to two places: 10000 cents to 11250 is 12.50.
    /// Decimal, not double, so 12.5 is exactly 12.5. Zero starting cash would divide by zero, so it is 0.
    /// </summary>
    public static decimal Percent(long change, long startingCash) =>
        startingCash == 0 ? 0 : Math.Round(change * 100m / startingCash, 2);
}
