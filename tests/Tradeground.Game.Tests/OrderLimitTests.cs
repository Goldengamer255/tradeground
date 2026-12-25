using Tradeground.Engine;
using Tradeground.Game.History;

namespace Tradeground.Game.Tests;

/// <summary>
/// Orders that are too big, priced absurdly, or not a real side or type get a plain-English "no" before
/// any arithmetic is done with them, so they can never overflow a sum and crash the request (or worse,
/// leave a room half-updated).
/// </summary>
public sealed class HistoryOrderLimitTests
{
    private const long Cash = 1_000_000; // 10,000.00 credits

    private readonly HistoryRoom _room;

    public HistoryOrderLimitTests()
    {
        _room = new HistoryRoom(Scenarios.WithCloses(10_000), Cash);
        _room.Join("alice", "Alice");
        _room.Join("bob", "Bob");
        _room.Start();
    }

    [Theory]
    [InlineData(OrderType.Limit)]
    [InlineData(OrderType.Market)]
    public void A_quantity_above_the_book_maximum_is_refused_politely_instead_of_overflowing(OrderType type)
    {
        // Before the fix, 10,000 x long.MaxValue overflowed in the cash check and the request crashed (HTTP 500).
        var result = _room.Submit(new OrderRequest("alice", Side.Buy, type, long.MaxValue, type == OrderType.Limit ? 10_000 : null));

        result.Status.ShouldBe(OrderStatus.Rejected);
        result.RejectReason.ShouldBe("One order can be for at most 1,000,000,000 units.");
    }

    [Fact]
    public void A_buy_priced_far_above_the_market_is_refused_before_its_cost_is_worked_out()
    {
        var result = _room.Submit(OrderRequest.Limit("alice", Side.Buy, price: long.MaxValue / 2, quantity: 3));

        result.Status.ShouldBe(OrderStatus.Rejected);
        result.RejectReason.ShouldNotBeNull().ShouldContain("at most 1,000 times the current price");
    }

    [Fact]
    public void A_sell_priced_far_above_the_market_is_refused_so_it_cannot_break_other_players_buys()
    {
        _room.Submit(OrderRequest.Market("alice", Side.Buy, 50)).FilledQuantity.ShouldBe(50);

        var absurd = _room.Submit(OrderRequest.Limit("alice", Side.Sell, price: long.MaxValue / 2, quantity: 50));

        absurd.Status.ShouldBe(OrderStatus.Rejected);
        // Before the fix the sell rested, and Bob's market buy below overflowed adding it into his cost.
        Should.NotThrow(() => _room.Submit(OrderRequest.Market("bob", Side.Buy, 1_000_000)));
    }

    [Fact]
    public void A_limit_price_of_exactly_1000_times_the_market_is_still_allowed()
    {
        _room.Submit(OrderRequest.Market("alice", Side.Buy, 5));

        _room.Submit(OrderRequest.Limit("alice", Side.Sell, _room.MaxLimitPrice, 5)).Status.ShouldBe(OrderStatus.Resting);
        _room.Submit(OrderRequest.Limit("alice", Side.Sell, _room.MaxLimitPrice + 1, 5)).Status.ShouldBe(OrderStatus.Rejected);
    }

    [Fact]
    public void A_stop_loss_for_more_than_the_book_maximum_is_refused_politely()
    {
        var result = _room.AddStop("alice", long.MaxValue, 9_000);

        result.Stop.ShouldBeNull();
        result.RejectReason.ShouldBe("One order can be for at most 1,000,000,000 units.");
    }

    [Fact]
    public void A_side_that_is_not_buy_or_sell_is_refused()
    {
        var result = _room.Submit(new OrderRequest("alice", (Side)7, OrderType.Limit, 1, 9_000));

        result.Status.ShouldBe(OrderStatus.Rejected);
        result.RejectReason.ShouldBe("Choose buy or sell, and market or limit.");
    }

    [Fact]
    public void One_player_can_have_at_most_50_orders_and_stop_losses_waiting()
    {
        _room.Submit(OrderRequest.Market("alice", Side.Buy, 10));
        for (var i = 0; i < 5; i++)
        {
            _room.AddStop("alice", 1, 9_000 - i).Stop.ShouldNotBeNull();
        }

        // Each resting buy is priced below the market so it waits on the book.
        for (var i = 0; i < HistoryRoom.MaxWaitingOrders - 5; i++)
        {
            _room.Submit(OrderRequest.Limit("alice", Side.Buy, 5_000 - i, 1)).Status.ShouldBe(OrderStatus.Resting);
        }

        var oneMore = _room.Submit(OrderRequest.Limit("alice", Side.Buy, 4_000, 1));
        oneMore.Status.ShouldBe(OrderStatus.Rejected);
        oneMore.RejectReason.ShouldNotBeNull().ShouldContain("50 orders and stop-losses waiting");
        _room.AddStop("alice", 1, 8_000).RejectReason.ShouldNotBeNull().ShouldContain("50 orders and stop-losses waiting");

        _room.Submit(OrderRequest.Market("alice", Side.Buy, 1)).Status.ShouldBe(OrderStatus.Filled, "market orders never wait, so they don't count");
        _room.Submit(OrderRequest.Limit("bob", Side.Buy, 4_000, 1)).Status.ShouldBe(OrderStatus.Resting, "the limit is per player");
    }
}

public sealed class MarketMakerOrderLimitTests
{
    // trader-dice: ten six-sided dice worth 1 each, so the contract settles between 10 and 60. Max order 20.
    private readonly GameRoom _room = new(TestModes.TraderDice(), seed: 42);

    public MarketMakerOrderLimitTests()
    {
        _room.Join("alice", "Alice");
        _room.Join("bob", "Bob");
    }

    [Fact]
    public void A_sell_at_an_absurd_price_is_refused_so_a_buyer_can_never_overflow_the_ledger()
    {
        var absurd = _room.Submit(OrderRequest.Limit("alice", Side.Sell, price: long.MaxValue / 2, quantity: 5));

        absurd.Status.ShouldBe(OrderStatus.Rejected);
        absurd.RejectReason.ShouldBe("That price is too high. The contract can never be worth more than 60, and limit prices can be at most 60000.");

        // Before the fix the sell rested; this buy then matched it, and price x quantity overflowed while the
        // trade was being booked: the book had traded but the ledger hadn't, and the room was broken for good.
        Should.NotThrow(() => _room.Submit(OrderRequest.Market("bob", Side.Buy, 5)));
        _room.OpenOrdersFor("alice").ShouldBeEmpty();
    }

    [Fact]
    public void A_side_that_is_not_buy_or_sell_cannot_get_round_the_position_limit()
    {
        // Before the fix, side 7 rested on the book as a sell but the risk check didn't count it as one,
        // so these three orders would have let Alice go 60 short against a limit of 50.
        for (var i = 0; i < 3; i++)
        {
            var result = _room.Submit(new OrderRequest("alice", (Side)7, OrderType.Limit, 20, 30));
            result.Status.ShouldBe(OrderStatus.Rejected);
            result.RejectReason.ShouldBe("Choose buy or sell, and market or limit.");
        }

        _room.OpenOrdersFor("alice").ShouldBeEmpty();
    }

    [Theory]
    [InlineData(long.MaxValue)]
    [InlineData(21L)]
    public void A_quantity_above_the_modes_maximum_is_refused_before_the_risk_check(long quantity)
    {
        // long.MaxValue used to wrap round to a negative number in the risk check's sum and pass it.
        var result = _room.Submit(OrderRequest.Limit("alice", Side.Buy, 30, quantity));

        result.Status.ShouldBe(OrderStatus.Rejected);
        result.RejectReason.ShouldBe("One order can be for at most 20 contracts.");
    }

    [Fact]
    public void A_price_up_to_1000_times_the_highest_possible_value_is_still_allowed()
    {
        _room.MaxLimitPrice.ShouldBe(60_000);
        _room.Submit(OrderRequest.Limit("alice", Side.Sell, 60_000, 1)).Status.ShouldBe(OrderStatus.Resting);
    }
}
