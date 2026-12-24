using Tradeground.Contracts;

namespace Tradeground.Api.Accounts;

/// <summary>The arithmetic behind the dashboard. Pure functions, so they are unit tested without a database.</summary>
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

    /// <summary>
    /// Accuracy of each full block of <paramref name="blockSize"/> decided calls, oldest first. Flat calls
    /// are skipped, as they are from accuracy. An unfinished last block is left out: 2 right out of 3
    /// would look like a 67% block when it is really too few calls to say anything.
    /// </summary>
    /// <remarks>
    /// Blocks rather than a moving average because each point then stands for different calls, so the
    /// line can be read plainly: "calls 31 to 40: 6 right".
    /// </remarks>
    public static IReadOnlyList<AccuracyBlock> RollingAccuracy(IEnumerable<bool?> callsInOrder, int blockSize)
    {
        ArgumentNullException.ThrowIfNull(callsInOrder);
        ArgumentOutOfRangeException.ThrowIfLessThan(blockSize, 1);

        var blocks = new List<AccuracyBlock>();
        int decided = 0, rightInBlock = 0;
        foreach (var correct in callsInOrder)
        {
            if (correct is not { } right)
            {
                continue;
            }

            decided++;
            if (right)
            {
                rightInBlock++;
            }

            if (decided % blockSize == 0)
            {
                blocks.Add(new AccuracyBlock(decided - blockSize + 1, decided, rightInBlock, Percent(rightInBlock, blockSize)));
                rightInBlock = 0;
            }
        }

        return blocks;
    }

    /// <summary>
    /// Current and best run of days in a row with at least one call. The current run still counts if
    /// the last day played was yesterday: today isn't over, so it hasn't been missed yet.
    /// </summary>
    public static (int Current, int Best) DayStreaks(IEnumerable<DateOnly> daysPlayed, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(daysPlayed);
        var days = daysPlayed.Distinct().Order().ToList();

        int best = 0, run = 0;
        DateOnly? previous = null;
        foreach (var day in days)
        {
            run = previous is { } p && p.AddDays(1) == day ? run + 1 : 1;
            best = Math.Max(best, run);
            previous = day;
        }

        // "run" is the run that ends on the last day played; it is only current if that was today or yesterday.
        var current = previous is { } last && last >= today.AddDays(-1) ? run : 0;
        return (current, best);
    }

    /// <summary>
    /// The first day of an activity calendar <paramref name="weeks"/> weeks wide that ends with the
    /// week containing <paramref name="today"/>. Weeks start on Monday, so each column is one week.
    /// </summary>
    public static DateOnly CalendarStart(DateOnly today, int weeks)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(weeks, 1);

        // DayOfWeek counts from Sunday = 0; shift it so Monday = 0 ... Sunday = 6.
        var daysSinceMonday = ((int)today.DayOfWeek + 6) % 7;
        return today.AddDays(-daysSinceMonday - (7 * (weeks - 1)));
    }
}
