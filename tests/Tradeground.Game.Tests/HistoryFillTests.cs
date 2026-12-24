using Tradeground.Engine;
using Tradeground.Game.History;

namespace Tradeground.Game.Tests;

/// <summary>The average-cost arithmetic behind the "your average buy price" line on the chart.</summary>
public sealed class CostBasisTests
{
    [Fact]
    public void Buying_at_two_prices_averages_them_by_units()
    {
        var cost = default(CostBasis).Buy(10, 10_000).Buy(30, 12_000);

        cost.AveragePrice.ShouldBe(11_500, "10 at 100.00 and 30 at 120.00 cost 4,600.00 for 40 units");
    }

    [Fact]
    public void Selling_part_of_a_holding_leaves_the_average_of_the_rest_unchanged()
    {
        var cost = default(CostBasis).Buy(10, 10_000).Buy(10, 11_000).Sell(5);

        cost.Units.ShouldBe(15);
        cost.AveragePrice.ShouldBe(10_500);
    }

    [Fact]
    public void Selling_everything_leaves_no_average_price()
    {
        var cost = default(CostBasis).Buy(7, 10_333).Sell(7);

        cost.ShouldBe(default(CostBasis));
        cost.AveragePrice.ShouldBeNull();
    }

    [Fact]
    public void A_fresh_buy_after_selling_out_starts_a_new_average()
    {
        var cost = default(CostBasis).Buy(10, 10_000).Sell(10).Buy(4, 9_000);

        cost.AveragePrice.ShouldBe(9_000);
    }
}

/// <summary>The fills and average price a player sees on their own chart.</summary>
public sealed class HistoryFillTests
{
    private const long Cash = 1_000_000;

    private static HistoryRoom Running(params long[] closes)
    {
        var room = new HistoryRoom(Scenarios.WithCloses(closes), Cash);
        room.Join("alice", "Alice");
        room.AddBots();
        room.Start();
        return room;
    }

    [Fact]
    public void A_buy_before_the_first_candle_is_marked_on_the_last_warm_up_candle()
    {
        var room = Running(10_000);

        room.Submit(OrderRequest.Market("alice", Side.Buy, 10));

        var fill = room.Account("alice").Fills.ShouldHaveSingleItem();
        fill.ShouldBe(new Fill(fill.Sequence, Scenarios.Warmup - 1, Side.Buy, 10, 10_005, ByStop: false));
    }

    [Fact]
    public void An_order_that_sweeps_several_prices_becomes_one_fill_at_its_average_price()
    {
        var room = new HistoryRoom(Scenarios.WithCloses(10_000), 100_000_000);
        room.Join("whale", "Whale");
        room.Start();

        var result = room.Submit(OrderRequest.Market("whale", Side.Buy, 5_000));

        result.Trades.Select(t => t.Price).Distinct().Count().ShouldBeGreaterThan(1);
        var fill = room.Account("whale").Fills.ShouldHaveSingleItem();
        fill.Quantity.ShouldBe(5_000);
        fill.AveragePrice.ShouldBe(result.Trades.Sum(t => t.Price * t.Quantity) / 5_000);
    }

    [Fact]
    public void The_average_price_follows_buys_and_sells_and_disappears_when_you_sell_out()
    {
        var room = Running(9_000);
        room.Account("alice").AverageCost.ShouldBeNull("nothing bought yet");

        room.Submit(OrderRequest.Market("alice", Side.Buy, 10)); // 10 at 100.05
        room.Advance(); // the price falls to 90.00; the house now sells at 90.04
        room.Submit(OrderRequest.Market("alice", Side.Buy, 10));
        room.Account("alice").AverageCost.ShouldBe((10 * 10_005 + 10 * 9_004) / 20);

        room.Submit(OrderRequest.Market("alice", Side.Sell, 5));
        room.Account("alice").AverageCost.ShouldBe((10 * 10_005 + 10 * 9_004) / 20, "selling never changes the average of what is left");

        room.Submit(OrderRequest.Market("alice", Side.Sell, 15));
        room.Account("alice").AverageCost.ShouldBeNull();
    }

    [Fact]
    public void A_stop_loss_sale_is_marked_as_one_on_the_candle_that_triggered_it()
    {
        var room = Running(9_600, 9_400);
        room.Submit(OrderRequest.Market("alice", Side.Buy, 10));
        room.AddStop("alice", 10, 9_500);

        room.Advance();
        room.Advance();

        var sale = room.Account("alice").Fills[^1];
        (sale.Side, sale.Quantity, sale.ByStop, sale.CandleIndex).ShouldBe((Side.Sell, 10L, true, Scenarios.Warmup + 1));
        sale.CandleIndex.ShouldBeLessThan(room.Revealed.Count, "a mark is always on a candle the player has already seen");
    }

    [Fact]
    public void A_resting_order_filled_by_the_house_is_marked_on_the_new_candle_at_the_players_price()
    {
        var room = Running(9_000);
        room.Submit(OrderRequest.Limit("alice", Side.Buy, 9_500, 10));

        room.Advance();

        var fill = room.Account("alice").Fills.ShouldHaveSingleItem();
        (fill.CandleIndex, fill.AveragePrice, fill.ByStop).ShouldBe((Scenarios.Warmup, 9_500L, false));
    }

    [Fact]
    public void Computer_traders_get_no_fills_or_average_price()
    {
        var room = Running(10_000);

        var holly = room.Seats.Single(s => s.Name == "Holly Holder");
        var account = room.Account(holly.TraderId);

        account.Units.ShouldBeGreaterThan(0, "Holly buys at the start");
        account.Fills.ShouldBeEmpty();
        account.AverageCost.ShouldBeNull();
    }
}
