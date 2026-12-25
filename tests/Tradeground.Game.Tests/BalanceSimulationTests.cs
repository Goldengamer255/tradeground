using System.Globalization;
using System.Text;
using Tradeground.Engine;
using Tradeground.Game.Charts;
using Tradeground.Game.History;
using Xunit.Abstractions;

namespace Tradeground.Game.Tests;

/// <summary>
/// Game balance, measured rather than guessed. Every shipped Trade Through History scenario is played
/// to the end with a few scripted players next to the four computer traders, and Up or Down is called
/// thousands of times by a coin. The facts check only what must always hold (money is conserved,
/// nobody goes below zero, the spread costs money); the reports print the numbers for a person to read.
/// </summary>
public sealed class BalanceSimulationTests(ITestOutputHelper output)
{
    /// <summary>10,000.00 credits: the smallest starting cash the API offers.</summary>
    private const long Cash = 1_000_000;

    private const string Player = "player";

    /// <summary>The starting cash choices the API offers (HistoryEndpoints.StartingCash).</summary>
    private static readonly long[] ApiCashLevels = [1_000_000, 10_000_000, 100_000_000];

    private static readonly HistoryLibrary Library = HistoryLibrary.LoadBuiltIn();

    public static TheoryData<string> ScenarioIds()
    {
        var data = new TheoryData<string>();
        foreach (var scenario in Library.Scenarios)
        {
            data.Add(scenario.Id);
        }

        return data;
    }

    public enum Strategy
    {
        DoNothing,
        BuyAndHold,
        Momentum,
        Random,
    }

    [Theory]
    [MemberData(nameof(ScenarioIds))]
    public void Doing_nothing_ends_with_exactly_the_starting_cash(string scenarioId)
    {
        var game = Simulate(Find(scenarioId), Strategy.DoNothing, Cash);

        var me = game.Room.Account(Player);
        me.Cash.ShouldBe(Cash);
        me.Units.ShouldBe(0);
        game.PlayerProfit.ShouldBe(0);
    }

    [Theory]
    [MemberData(nameof(ScenarioIds))]
    public void Money_is_conserved_and_nobody_goes_negative_whatever_the_player_does(string scenarioId)
    {
        foreach (var strategy in Enum.GetValues<Strategy>())
        {
            // Simulate checks cash, units and conservation after every candle; this is the end state.
            var game = Simulate(Find(scenarioId), strategy, Cash);

            // Everyone is valued at the same final close, and every unit someone owns the house sold,
            // so all the profits and losses, the house's included, add up to exactly zero.
            var everyone = game.Room.Result!.Ranking.Sum(r => r.ProfitAndLoss) + game.HouseProfit;
            everyone.ShouldBe(0, $"{strategy}: one account's gain is exactly another's loss");

            foreach (var rank in game.Room.Result.Ranking)
            {
                rank.Cash.ShouldBeGreaterThanOrEqualTo(0, $"{strategy}: {rank.Seat.Name}'s cash");
                rank.Units.ShouldBeGreaterThanOrEqualTo(0, $"{strategy}: {rank.Seat.Name}'s units");
                rank.Value.ShouldBeGreaterThanOrEqualTo(0, $"{strategy}: {rank.Seat.Name}'s value");
            }
        }
    }

    [Theory]
    [MemberData(nameof(ScenarioIds))]
    public void An_instant_round_trip_always_loses_the_spread(string scenarioId)
    {
        var room = new HistoryRoom(Find(scenarioId), Cash);
        room.Join(Player, "Player");
        room.Start();

        while (true)
        {
            var before = room.Account(Player).Cash;
            foreach (var size in new long[] { 1, 10, 50 })
            {
                // Prices climb past 500 in some scenarios, so cap the size at what half the cash buys.
                var quantity = Math.Max(1, Math.Min(size, room.AffordableBuy(Player) / 2));
                var cashBefore = room.Account(Player).Cash;
                room.Submit(OrderRequest.Market(Player, Side.Buy, quantity)).FilledQuantity.ShouldBe(quantity);
                room.Submit(OrderRequest.Market(Player, Side.Sell, quantity)).FilledQuantity.ShouldBe(quantity);
                room.Account(Player).Units.ShouldBe(0);
                room.Account(Player).Cash.ShouldBeLessThan(cashBefore, $"buying {quantity} and selling at once at {PriceIndex.Format(room.Price)} must cost the spread");
            }

            room.Account(Player).Cash.ShouldBeLessThan(before);
            if (room.Advance().Finished)
            {
                break;
            }
        }
    }

    [Fact]
    public void A_coin_flip_is_right_about_half_the_time_at_Up_or_Down()
    {
        var (right, wrong, flat) = CoinFlips(rounds: 20_000, seed: 2026);

        var hitRate = (double)right / (right + wrong);
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Coin flip over {right + wrong + flat:N0} calls: {right:N0} right, {wrong:N0} wrong, {flat:N0} flat, hit rate {hitRate:P2}"));
        hitRate.ShouldBeInRange(0.47, 0.53, "a coin can't know the future, so it should be right about half the time");
    }

    [Fact]
    public void Report_Trade_Through_History_profit_and_loss()
    {
        var text = new StringBuilder();
        var strategies = Enum.GetValues<Strategy>();
        var bots = ComputerTrader.Roster.Select(b => b.Name).ToList();

        text.AppendLine(CultureInfo.InvariantCulture, $"Trade Through History, starting cash {PriceIndex.Format(Cash)}. Profit and loss in credits, valued at the final close.");
        text.AppendLine("The bots' columns come from the do-nothing game, so the player's trades don't affect them.");
        text.AppendLine();

        var header = new List<string> { "Scenario", "End", "Hold bench" };
        header.AddRange(strategies.Select(s => $"P:{s}"));
        header.AddRange(bots);
        header.Add("House");

        var rows = new List<List<string>>();
        var totals = new Dictionary<string, List<long>>();
        void Add(string column, long value)
        {
            if (!totals.TryGetValue(column, out var list))
            {
                list = [];
                totals[column] = list;
            }

            list.Add(value);
        }

        foreach (var scenario in Library.Scenarios)
        {
            var games = strategies.ToDictionary(s => s, s => Simulate(scenario, s, Cash));
            var baseline = games[Strategy.DoNothing];
            var row = new List<string>
            {
                scenario.Id,
                PriceIndex.Format(baseline.Room.Result!.EndPrice),
                Money(baseline.Room.Result.BuyAndHoldValue - Cash),
            };

            Add("Hold bench", baseline.Room.Result.BuyAndHoldValue - Cash);
            foreach (var strategy in strategies)
            {
                row.Add(Money(games[strategy].PlayerProfit));
                Add($"P:{strategy}", games[strategy].PlayerProfit);
            }

            foreach (var bot in bots)
            {
                row.Add(Money(baseline.Profit(bot)));
                Add(bot, baseline.Profit(bot));
            }

            row.Add(Money(baseline.HouseProfit));
            Add("House", baseline.HouseProfit);
            rows.Add(row);
        }

        rows.Add(["MEAN", "", .. header.Skip(2).Select(c => Money((long)totals[c].Average()))]);
        rows.Add(["WINS (>0)", "", .. header.Skip(2).Select(c => $"{totals[c].Count(v => v > 0)}/{totals[c].Count}")]);
        rows.Add(["WORST", "", .. header.Skip(2).Select(c => Money(totals[c].Min()))]);
        rows.Add(["BEST", "", .. header.Skip(2).Select(c => Money(totals[c].Max()))]);
        AppendTable(text, header, rows);

        // Who comes first in each game, counting only the player strategies that actually trade.
        text.AppendLine();
        text.AppendLine("Winner of each game (player plays buy-and-hold / momentum / random against the four bots):");
        foreach (var scenario in Library.Scenarios)
        {
            var winners = new[] { Strategy.BuyAndHold, Strategy.Momentum, Strategy.Random }
                .Select(s => Simulate(scenario, s, Cash).Room.Result!.Ranking[0].Seat.Name);
            text.AppendLine(CultureInfo.InvariantCulture, $"  {scenario.Id,-24} {string.Join(" / ", winners)}");
        }

        // Bigger starting cash means bigger orders against the same house ladder shape.
        text.AppendLine();
        text.AppendLine("Buy-and-hold at every starting cash the API offers: share of the cash the player could invest on the first click, and P&L as % of starting cash.");
        var cashHeader = new List<string> { "Scenario" };
        foreach (var level in ApiCashLevels)
        {
            cashHeader.Add($"Invested@{PriceIndex.Format(level)}");
            cashHeader.Add($"P&L%@{PriceIndex.Format(level)}");
        }

        var cashRows = new List<List<string>>();
        foreach (var scenario in Library.Scenarios)
        {
            var row = new List<string> { scenario.Id };
            foreach (var level in ApiCashLevels)
            {
                var game = Simulate(scenario, Strategy.BuyAndHold, level);
                row.Add(Percent(game.FirstBuyNotional, level));
                row.Add(Percent(game.PlayerProfit, level));
            }

            cashRows.Add(row);
        }

        AppendTable(text, cashHeader, cashRows);
        output.WriteLine(text.ToString());
    }

    [Fact]
    public void Report_Up_or_Down_base_rates()
    {
        var library = ChartLibrary.LoadBuiltIn();
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"Up or Down: every one of the {library.Moments.Count} chart moments, called on each timeframe by fixed rules.");
        text.AppendLine("Trend = call the direction of the 60-candle history; Reversal = the opposite. Hit rate ignores flat charts.");
        text.AppendLine();

        var header = new List<string> { "Timeframe", "Up", "Down", "Flat", "Always up", "Always down", "Trend", "Reversal" };
        var rows = new List<List<string>>();
        foreach (var timeframe in ChartLibrary.Timeframes)
        {
            int up = 0, down = 0, flat = 0, trendRight = 0, trendCounted = 0;
            foreach (var moment in library.Moments)
            {
                var frame = moment.Frame(timeframe);
                var end = frame[^1].Close;
                var now = moment.PriceNow;
                if (end == now)
                {
                    flat++;
                    continue;
                }

                var wentUp = end > now;
                if (wentUp)
                {
                    up++;
                }
                else
                {
                    down++;
                }

                var history = frame[0].Close;
                if (history != now)
                {
                    trendCounted++;
                    if (now > history == wentUp)
                    {
                        trendRight++;
                    }
                }
            }

            rows.Add(
            [
                timeframe.Id,
                up.ToString(CultureInfo.InvariantCulture),
                down.ToString(CultureInfo.InvariantCulture),
                flat.ToString(CultureInfo.InvariantCulture),
                Rate(up, up + down),
                Rate(down, up + down),
                Rate(trendRight, trendCounted),
                Rate(trendCounted - trendRight, trendCounted),
            ]);
        }

        AppendTable(text, header, rows);

        text.AppendLine();
        foreach (var seed in new ulong[] { 1, 2026, 424242 })
        {
            var (right, wrong, flat) = CoinFlips(rounds: 20_000, seed);
            text.AppendLine(CultureInfo.InvariantCulture, $"Coin flip, seed {seed}: {right:N0} right, {wrong:N0} wrong, {flat:N0} flat, hit rate {Rate(right, right + wrong)}");
        }

        output.WriteLine(text.ToString());
    }

    /// <summary>Plays a ChartRun with a random timeframe and a random call each round.</summary>
    private static (int Right, int Wrong, int Flat) CoinFlips(int rounds, ulong seed)
    {
        var run = new ChartRun(ChartLibrary.LoadBuiltIn(), seed);
        var coin = new DeterministicRandom(seed ^ 0xC01DC0FFEEUL);
        for (var i = 0; i < rounds; i++)
        {
            run.Next();
            var timeframe = ChartLibrary.Timeframes[coin.Next(0, ChartLibrary.Timeframes.Count)];
            run.Call(coin.Next(0, 2) == 0 ? Direction.Up : Direction.Down, timeframe);
        }

        (run.Right + run.Wrong + run.Flat).ShouldBe(rounds);
        return (run.Right, run.Wrong, run.Flat);
    }

    private sealed record Game(HistoryRoom Room, long HouseProfit, long FirstBuyNotional)
    {
        public long PlayerProfit => Profit("Player");

        public long Profit(string name) => Room.Result!.Ranking.Single(r => r.Seat.Name == name).ProfitAndLoss;
    }

    /// <summary>
    /// One whole game: the player and the four bots. The player acts after the bots on every candle,
    /// the way a person sees the new candle and then clicks. Invariants are checked after every step.
    /// </summary>
    private static Game Simulate(HistoryScenario scenario, Strategy strategy, long cash)
    {
        var room = new HistoryRoom(scenario, cash);
        room.Join(Player, "Player");
        room.AddBots();
        room.Start();

        var random = new DeterministicRandom(7);
        long firstBuy = 0;
        while (true)
        {
            var notional = Act(room, strategy, random);
            if (firstBuy == 0)
            {
                firstBuy = notional;
            }

            CheckInvariants(room, cash);
            if (room.Advance().Finished)
            {
                break;
            }
        }

        CheckInvariants(room, cash);
        var house = room.Ledger.Get(HistoryRoom.HouseId);
        var houseProfit = house.Cash + (house.Position * room.Result!.EndPrice) - cash;
        return new Game(room, houseProfit, firstBuy);
    }

    /// <summary>The player's move for this candle. Returns what any buy cost, so the report can show how much went in.</summary>
    private static long Act(HistoryRoom room, Strategy strategy, DeterministicRandom random)
    {
        var units = room.Account(Player).Units;
        switch (strategy)
        {
            case Strategy.BuyAndHold when room.Played == 0:
                return Buy(room, room.AffordableBuy(Player));

            case Strategy.Momentum:
                var closes = room.Revealed;
                if (closes[^1].Close > closes[^2].Close && units == 0)
                {
                    return Buy(room, room.AffordableBuy(Player));
                }

                if (closes[^1].Close < closes[^2].Close && units > 0)
                {
                    Sell(room, units);
                }

                return 0;

            case Strategy.Random:
                switch (random.Next(0, 3))
                {
                    case 1:
                        return Buy(room, room.AffordableBuy(Player) * random.Next(1, 101) / 100);
                    case 2:
                        Sell(room, units * random.Next(1, 101) / 100);
                        break;
                }

                return 0;

            default:
                return 0;
        }
    }

    private static long Buy(HistoryRoom room, long quantity)
    {
        if (quantity <= 0)
        {
            return 0;
        }

        var result = room.Submit(OrderRequest.Market(Player, Side.Buy, quantity));
        result.FilledQuantity.ShouldBe(quantity, "AffordableBuy promised these units were for sale and affordable");
        return result.Trades.Sum(t => t.Price * t.Quantity);
    }

    private static void Sell(HistoryRoom room, long quantity)
    {
        if (quantity > 0)
        {
            room.Submit(OrderRequest.Market(Player, Side.Sell, quantity)).FilledQuantity.ShouldBeGreaterThan(0);
        }
    }

    private static void CheckInvariants(HistoryRoom room, long cash)
    {
        room.Ledger.TotalCash.ShouldBe(cash * room.Ledger.Accounts.Count, "cash only moves between accounts");
        room.Ledger.TotalPosition.ShouldBe(0, "every unit someone owns, the house sold");
        foreach (var seat in room.Seats)
        {
            var account = room.Ledger.Get(seat.TraderId);
            account.Cash.ShouldBeGreaterThanOrEqualTo(0, $"{seat.Name} can't spend money they don't have");
            account.Position.ShouldBeGreaterThanOrEqualTo(0, $"{seat.Name} can't sell what they don't own");
        }
    }

    private static HistoryScenario Find(string id) => Library.Scenarios.Single(s => s.Id == id);

    private static string Money(long cents) => (cents / 100m).ToString("+#,##0.00;-#,##0.00;0.00", CultureInfo.InvariantCulture);

    private static string Percent(long part, long whole) => (part * 100m / whole).ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture) + "%";

    private static string Rate(int part, int whole) => whole == 0 ? "-" : (part * 100m / whole).ToString("0.0", CultureInfo.InvariantCulture) + "%";

    private static void AppendTable(StringBuilder text, IReadOnlyList<string> header, IReadOnlyList<List<string>> rows)
    {
        var widths = header.Select((h, i) => Math.Max(h.Length, rows.Max(r => r[i].Length))).ToList();
        string Line(IReadOnlyList<string> cells) =>
            string.Join("  ", cells.Select((c, i) => i == 0 ? c.PadRight(widths[i]) : c.PadLeft(widths[i])));

        text.AppendLine(Line(header));
        text.AppendLine(string.Join("  ", widths.Select(w => new string('-', w))));
        foreach (var row in rows)
        {
            text.AppendLine(Line(row));
        }
    }
}
