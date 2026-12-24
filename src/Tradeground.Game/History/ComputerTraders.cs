namespace Tradeground.Game.History;

public enum BotKind
{
    HollyHolder,
    TrendTom,
    PanicPete,
    DipDana,
}

public enum BotMove
{
    Hold,
    BuyAll,
    SellAll,
}

/// <summary>Who a computer trader is and, in one sentence, how it trades. Shown to players before the game.</summary>
public sealed record BotProfile(BotKind Kind, string Name, string Style);

/// <summary>
/// A computer trader: one simple, fixed rule, so players can learn from comparing themselves with it.
/// Each looks only at closes already revealed, so bots can't see the future either. No randomness:
/// the same market always gets the same decisions.
/// </summary>
/// <remarks>Each bot is all-in or all-out: it buys with all its cash or sells everything it owns.</remarks>
public abstract class ComputerTrader(BotProfile profile)
{
    public static readonly IReadOnlyList<BotProfile> Roster =
    [
        new(BotKind.HollyHolder, "Holly Holder", "Buys with all her money at the start and never sells."),
        new(BotKind.TrendTom, "Trend Tom", "Owns the market while the price is above its 10-candle average, and sells when it drops below."),
        new(BotKind.PanicPete, "Panic Pete", "Buys after three rises in a row, and panics out after an 8% drop from the top."),
        new(BotKind.DipDana, "Dip Dana", "Buys after a 5% fall from the recent high, and sells once she is 5% up."),
    ];

    public BotProfile Profile { get; } = profile;

    public static ComputerTrader Create(BotKind kind) => kind switch
    {
        BotKind.HollyHolder => new HollyHolder(),
        BotKind.TrendTom => new TrendTom(),
        BotKind.PanicPete => new PanicPete(),
        BotKind.DipDana => new DipDana(),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>
    /// What to do now. <paramref name="closes"/> is every close revealed so far, oldest first,
    /// warm-up included; <paramref name="holding"/> is whether the bot owns any units.
    /// </summary>
    public abstract BotMove Decide(IReadOnlyList<long> closes, bool holding);

    /// <summary>Told after a buy actually filled, so rules like "sell 5% above where I bought" work.</summary>
    public virtual void Bought(long price)
    {
    }

    private static BotProfile ProfileOf(BotKind kind) => Roster.Single(p => p.Kind == kind);

    private sealed class HollyHolder() : ComputerTrader(ProfileOf(BotKind.HollyHolder))
    {
        private bool _done;

        public override BotMove Decide(IReadOnlyList<long> closes, bool holding)
        {
            if (_done || holding)
            {
                return BotMove.Hold;
            }

            _done = true;
            return BotMove.BuyAll;
        }
    }

    private sealed class TrendTom() : ComputerTrader(ProfileOf(BotKind.TrendTom))
    {
        private const int Window = 10;

        public override BotMove Decide(IReadOnlyList<long> closes, bool holding)
        {
            if (closes.Count < Window)
            {
                return BotMove.Hold;
            }

            // Compare close x 10 with the sum of the last 10 closes: the same as close vs the average,
            // without dividing (and so without rounding).
            var sum = closes.Skip(closes.Count - Window).Sum();
            var scaledClose = closes[^1] * Window;
            if (!holding && scaledClose > sum)
            {
                return BotMove.BuyAll;
            }

            return holding && scaledClose < sum ? BotMove.SellAll : BotMove.Hold;
        }
    }

    private sealed class PanicPete() : ComputerTrader(ProfileOf(BotKind.PanicPete))
    {
        private long _peak;

        public override BotMove Decide(IReadOnlyList<long> closes, bool holding)
        {
            var close = closes[^1];
            if (holding)
            {
                _peak = Math.Max(_peak, close);

                // An 8% drop from the best price since buying: close <= peak x 0.92, in integers.
                return close * 100 <= _peak * 92 ? BotMove.SellAll : BotMove.Hold;
            }

            var threeRises = closes.Count >= 4 && closes[^1] > closes[^2] && closes[^2] > closes[^3] && closes[^3] > closes[^4];
            return threeRises ? BotMove.BuyAll : BotMove.Hold;
        }

        public override void Bought(long price) => _peak = price;
    }

    private sealed class DipDana() : ComputerTrader(ProfileOf(BotKind.DipDana))
    {
        private const int Window = 10;
        private long _entry;

        public override BotMove Decide(IReadOnlyList<long> closes, bool holding)
        {
            var close = closes[^1];
            if (holding)
            {
                return _entry > 0 && close * 100 >= _entry * 105 ? BotMove.SellAll : BotMove.Hold;
            }

            // A dip: at least 5% below the highest close of the last 10.
            var recentHigh = closes.Skip(Math.Max(0, closes.Count - Window)).Max();
            return close * 100 <= recentHigh * 95 ? BotMove.BuyAll : BotMove.Hold;
        }

        public override void Bought(long price) => _entry = price;
    }
}
