using System.Globalization;
using System.Text;
using FsCheck.Xunit;

namespace Tradeground.Engine.Tests;

/// <summary>
/// Invariant tests: FsCheck generates random streams of limit orders, market orders, cancels,
/// cancels by the wrong player and out-of-range requests from several players. A tiny reference
/// model (a plain list of orders, searched by brute force) runs alongside the real book, and every
/// rule below is checked after EVERY step, not just at the end, so a rule that breaks for one step
/// and then "heals" is still caught.
/// </summary>
public sealed class OrderBookInvariantTests
{
    private const int Runs = 200;
    private const long MaxQuantity = 40;
    private const long StartingCash = 10_000_000;
    private const long StartingUnits = 10_000;
    private static readonly string[] Players = ["p0", "p1", "p2", "p3", "p4"];

    [Property(MaxTest = Runs)]
    public void Book_is_never_crossed_after_any_step(int[] ops)
    {
        Run(ops, (book, _, _) =>
        {
            if (book.BestBid is { } bid && book.BestAsk is { } ask)
            {
                bid.ShouldBeLessThan(ask, "a crossed book means a trade that should have happened did not");
            }
        });
    }

    /// <summary>
    /// Price-time priority: best price first, and at one price the earliest arrival first.
    /// The reference model finds the next maker by brute force (sort everything by price, then
    /// by sequence), so the engine's trades, self-trade cancels and statuses must match it exactly.
    /// </summary>
    [Property(MaxTest = Runs)]
    public void Fills_follow_price_time_priority(int[] ops)
    {
        Run(ops, (_, step, _) =>
        {
            if (step is not SubmitStep { Expected: { } expected, Actual: var actual })
            {
                return;
            }

            actual.OrderId.ShouldBe(expected.OrderId);
            actual.Status.ShouldBe(expected.Status);
            actual.Trades.ShouldBe(expected.Trades, "trades must hit makers in price, then arrival, order");
            actual.SelfTradeCancelledOrderIds.ShouldBe(expected.SelfTradeCancelledOrderIds);
            actual.FilledQuantity.ShouldBe(expected.FilledQuantity);
            actual.RestingQuantity.ShouldBe(expected.RestingQuantity);

            // Within one price level, makers are consumed in strictly increasing arrival order.
            foreach (var level in actual.Trades.GroupBy(t => t.Price))
            {
                var makerSequences = level.Select(t => step.MakerSequences[t.MakerOrderId]).ToList();
                makerSequences.ShouldBe(makerSequences.Order().ToList());
            }
        });
    }

    [Property(MaxTest = Runs)]
    public void Book_matches_the_reference_model_after_every_step(int[] ops)
    {
        Run(ops, (book, _, model) =>
        {
            book.OpenOrderCount.ShouldBe(model.Resting.Count);
            book.LastSequence.ShouldBe(model.LastSequence);

            foreach (var expected in model.Resting)
            {
                var order = book.FindOrder(expected.Id).ShouldNotBeNull();
                order.TraderId.ShouldBe(expected.TraderId);
                order.Side.ShouldBe(expected.Side);
                order.Price.ShouldBe(expected.Price);
                order.Remaining.ShouldBe(expected.Remaining);
                order.Sequence.ShouldBe(expected.Sequence);
            }

            var snapshot = book.GetSnapshot(depth: int.MaxValue);
            snapshot.Bids.ShouldBe(model.Depth(Side.Buy));
            snapshot.Asks.ShouldBe(model.Depth(Side.Sell));
        });
    }

    [Property(MaxTest = Runs)]
    public void No_empty_or_overfilled_order_ever_rests(int[] ops)
    {
        Run(ops, (book, _, model) =>
        {
            foreach (var id in model.AllAcceptedIds)
            {
                if (book.FindOrder(id) is { } order)
                {
                    order.Remaining.ShouldBeGreaterThan(0, $"order {id} rests with nothing left to trade");
                    order.Remaining.ShouldBeLessThanOrEqualTo(order.Quantity);
                }
            }

            var snapshot = book.GetSnapshot(depth: int.MaxValue);
            foreach (var level in snapshot.Bids.Concat(snapshot.Asks))
            {
                level.Quantity.ShouldBeGreaterThan(0);
                level.OrderCount.ShouldBeGreaterThan(0);
            }

            snapshot.Bids.Select(l => l.Price).ShouldBe(snapshot.Bids.Select(l => l.Price).OrderDescending().Distinct());
            snapshot.Asks.Select(l => l.Price).ShouldBe(snapshot.Asks.Select(l => l.Price).Order().Distinct());
        });
    }

    /// <summary>
    /// Double-entry conservation: replay every trade into a ledger of cash and units. Each trade
    /// must move exactly the same amount out of one account and into another, so the totals
    /// across all accounts never change.
    /// </summary>
    [Property(MaxTest = Runs)]
    public void Cash_and_units_are_conserved_by_every_trade(int[] ops)
    {
        var cash = Players.ToDictionary(p => p, _ => StartingCash);
        var units = Players.ToDictionary(p => p, _ => StartingUnits);
        var totalCash = StartingCash * Players.Length;
        var totalUnits = StartingUnits * Players.Length;

        Run(ops, (_, step, _) =>
        {
            foreach (var trade in step.Trades)
            {
                trade.Quantity.ShouldBeGreaterThan(0);
                trade.Price.ShouldBeGreaterThan(0);

                var notional = checked(trade.Price * trade.Quantity);
                var cashBefore = cash[trade.BuyerId] + cash[trade.SellerId];
                var unitsBefore = units[trade.BuyerId] + units[trade.SellerId];

                cash[trade.BuyerId] -= notional;
                cash[trade.SellerId] += notional;
                units[trade.BuyerId] += trade.Quantity;
                units[trade.SellerId] -= trade.Quantity;

                (cash[trade.BuyerId] + cash[trade.SellerId]).ShouldBe(cashBefore, "the debit and the credit must be equal");
                (units[trade.BuyerId] + units[trade.SellerId]).ShouldBe(unitsBefore);
            }

            cash.Values.Sum().ShouldBe(totalCash);
            units.Values.Sum().ShouldBe(totalUnits);
        });
    }

    /// <summary>
    /// Quantity conservation per order: every unit of every accepted order is, at every moment,
    /// exactly one of filled, still resting, cancelled, or discarded (a market order's unfilled rest).
    /// </summary>
    [Property(MaxTest = Runs)]
    public void Every_unit_of_every_order_is_accounted_for(int[] ops)
    {
        Run(ops, (book, _, model) =>
        {
            foreach (var id in model.AllAcceptedIds)
            {
                var resting = book.FindOrder(id)?.Remaining ?? 0;
                var ledger = model.Accounting[id];
                (ledger.Filled + resting + ledger.Cancelled + ledger.Discarded).ShouldBe(ledger.Original, $"order {id} lost or gained units");
            }
        });
    }

    [Property(MaxTest = Runs)]
    public void A_player_never_trades_with_themselves(int[] ops)
    {
        Run(ops, (_, step, _) =>
        {
            foreach (var trade in step.Trades)
            {
                trade.BuyerId.ShouldNotBe(trade.SellerId);
            }

            if (step is SubmitStep { Request: var request, Actual: var result })
            {
                // Self-trade prevention only ever cancels the aggressor's OWN resting orders.
                foreach (var cancelled in result.SelfTradeCancelledOrderIds)
                {
                    step.MakerOwners[cancelled].ShouldBe(request.TraderId);
                }
            }
        });
    }

    /// <summary>
    /// A successful cancel removes the order completely (from the id map, its price level and the
    /// depth totals), and cancelling it again is a harmless no-op that changes nothing.
    /// </summary>
    [Property(MaxTest = Runs)]
    public void Cancel_removes_the_order_fully_and_is_idempotent(int[] ops)
    {
        Run(ops, (book, step, model) =>
        {
            if (step is not CancelStep { ByOwner: true, Cancelled: true } cancel)
            {
                return;
            }

            book.FindOrder(cancel.OrderId).ShouldBeNull();
            model.Resting.ShouldNotContain(o => o.Id == cancel.OrderId);

            var before = Fingerprint(book, model);
            book.Cancel(cancel.OrderId, cancel.TraderId).ShouldBeFalse("a second cancel must report nothing was cancelled");
            book.Cancel(cancel.OrderId, cancel.TraderId).ShouldBeFalse();
            Fingerprint(book, model).ShouldBe(before, "a repeated cancel must not change the book");
        });
    }

    [Property(MaxTest = Runs)]
    public void Cancel_by_another_player_or_of_a_dead_order_changes_nothing(int[] ops)
    {
        Run(ops, (book, step, model) =>
        {
            if (step is CancelStep { ByOwner: false } wrongOwner)
            {
                wrongOwner.Cancelled.ShouldBeFalse("only the owner may cancel an order");
                step.FingerprintBefore.ShouldBe(Fingerprint(book, model));
            }
            else if (step is CancelStep { ByOwner: true, WasResting: false } dead)
            {
                dead.Cancelled.ShouldBeFalse("a filled or already-cancelled order cannot be cancelled");
                step.FingerprintBefore.ShouldBe(Fingerprint(book, model));
            }
        });
    }

    /// <summary>
    /// Out-of-range requests (zero, negative or over-cap quantity, missing or non-positive limit
    /// price, a market order with a price, blank player, undefined enum values) are rejected and
    /// leave the book exactly as it was: no trades, no resting order, no sequence consumed.
    /// </summary>
    [Property(MaxTest = Runs)]
    public void Out_of_range_inputs_are_rejected_without_mutating_state(int[] ops)
    {
        Run(ops, (book, step, model) =>
        {
            if (step is not SubmitStep { IsInvalid: true, Actual: var result })
            {
                return;
            }

            result.Status.ShouldBe(OrderStatus.Rejected);
            result.RejectReason.ShouldNotBeNullOrWhiteSpace();
            result.Trades.ShouldBeEmpty();
            result.SelfTradeCancelledOrderIds.ShouldBeEmpty();
            result.FilledQuantity.ShouldBe(0);
            result.RestingQuantity.ShouldBe(0);
            book.FindOrder(result.OrderId).ShouldBeNull();
            Fingerprint(book, model).ShouldBe(step.FingerprintBefore);
        });
    }

    [Fact]
    public void Quantity_exactly_at_the_cap_is_accepted_and_one_over_is_rejected()
    {
        var book = new OrderBook("CAP", MaxQuantity);

        book.Submit(OrderRequest.Limit("p0", Side.Buy, 100, MaxQuantity)).Status.ShouldBe(OrderStatus.Resting);
        book.Submit(OrderRequest.Limit("p1", Side.Sell, 100, MaxQuantity + 1)).Status.ShouldBe(OrderStatus.Rejected);
        book.Submit(OrderRequest.Market("p1", Side.Sell, MaxQuantity + 1)).Status.ShouldBe(OrderStatus.Rejected);

        book.OpenOrderCount.ShouldBe(1);
        book.BestBid.ShouldBe(100);
        book.BestAsk.ShouldBeNull();
    }

    // ---------------------------------------------------------------------------------------------
    // Harness
    // ---------------------------------------------------------------------------------------------

    private abstract record Step(
        string FingerprintBefore,
        IReadOnlyList<Trade> Trades,
        IReadOnlyDictionary<long, long> MakerSequences,
        IReadOnlyDictionary<long, string> MakerOwners);

    private sealed record SubmitStep(
        OrderRequest Request,
        bool IsInvalid,
        OrderResult? Expected,
        OrderResult Actual,
        string FingerprintBefore,
        IReadOnlyDictionary<long, long> MakerSequences,
        IReadOnlyDictionary<long, string> MakerOwners)
        : Step(FingerprintBefore, Actual.Trades, MakerSequences, MakerOwners);

    private sealed record CancelStep(
        long OrderId,
        string TraderId,
        bool ByOwner,
        bool WasResting,
        bool Cancelled,
        string FingerprintBefore,
        IReadOnlyDictionary<long, long> MakerSequences,
        IReadOnlyDictionary<long, string> MakerOwners)
        : Step(FingerprintBefore, [], MakerSequences, MakerOwners);

    private sealed class ModelOrder(long id, string traderId, Side side, long price, long remaining, long sequence)
    {
        public long Id { get; } = id;
        public string TraderId { get; } = traderId;
        public Side Side { get; } = side;
        public long Price { get; } = price;
        public long Remaining { get; set; } = remaining;
        public long Sequence { get; } = sequence;
    }

    private sealed class Accounting(long original)
    {
        public long Original { get; } = original;
        public long Filled { get; set; }
        public long Cancelled { get; set; }
        public long Discarded { get; set; }
    }

    /// <summary>
    /// The slowest, most obvious possible order book: one flat list, searched in full for every fill.
    /// It is too simple to have the bugs an optimised book can have, which is what makes it a useful oracle.
    /// </summary>
    private sealed class ReferenceModel
    {
        private long _nextOrderId = 1;
        private long _nextSequence = 1;

        public List<ModelOrder> Resting { get; } = [];
        public List<long> AllAcceptedIds { get; } = [];
        public Dictionary<long, Accounting> Accounting { get; } = [];
        public Dictionary<long, string> Owners { get; } = [];
        public long LastSequence => _nextSequence - 1;

        public long Reject() => _nextOrderId++;

        public OrderResult Submit(OrderRequest request)
        {
            var orderId = _nextOrderId++;
            AllAcceptedIds.Add(orderId);
            Owners[orderId] = request.TraderId;
            var accounting = new Accounting(request.Quantity);
            Accounting[orderId] = accounting;

            var trades = new List<Trade>();
            var selfCancels = new List<long>();
            var remaining = request.Quantity;
            var isBuy = request.Side == Side.Buy;

            while (remaining > 0)
            {
                var maker = Resting
                    .Where(o => o.Side != request.Side)
                    .OrderBy(o => isBuy ? o.Price : -o.Price)
                    .ThenBy(o => o.Sequence)
                    .FirstOrDefault();

                if (maker is null)
                {
                    break;
                }

                if (request.Type == OrderType.Limit &&
                    (isBuy ? request.LimitPrice!.Value < maker.Price : request.LimitPrice!.Value > maker.Price))
                {
                    break;
                }

                if (maker.TraderId == request.TraderId)
                {
                    Resting.Remove(maker);
                    selfCancels.Add(maker.Id);
                    Accounting[maker.Id].Cancelled += maker.Remaining;
                    continue;
                }

                var quantity = Math.Min(remaining, maker.Remaining);
                remaining -= quantity;
                maker.Remaining -= quantity;
                accounting.Filled += quantity;
                Accounting[maker.Id].Filled += quantity;

                trades.Add(new Trade(
                    _nextSequence++,
                    maker.Price,
                    quantity,
                    isBuy ? orderId : maker.Id,
                    isBuy ? maker.Id : orderId,
                    isBuy ? request.TraderId : maker.TraderId,
                    isBuy ? maker.TraderId : request.TraderId,
                    request.Side));

                if (maker.Remaining == 0)
                {
                    Resting.Remove(maker);
                }
            }

            var filled = request.Quantity - remaining;
            if (remaining == 0)
            {
                return new OrderResult(orderId, OrderStatus.Filled, trades, filled, 0, selfCancels, null);
            }

            if (request.Type == OrderType.Market)
            {
                accounting.Discarded = remaining;
                return new OrderResult(orderId, OrderStatus.RemainderCancelled, trades, filled, 0, selfCancels, null);
            }

            Resting.Add(new ModelOrder(orderId, request.TraderId, request.Side, request.LimitPrice!.Value, remaining, _nextSequence++));
            var status = filled > 0 ? OrderStatus.PartiallyFilled : OrderStatus.Resting;
            return new OrderResult(orderId, status, trades, filled, remaining, selfCancels, null);
        }

        public void Cancel(long orderId)
        {
            var order = Resting.Single(o => o.Id == orderId);
            Resting.Remove(order);
            Accounting[orderId].Cancelled += order.Remaining;
        }

        public List<DepthLevel> Depth(Side side) =>
            Resting
                .Where(o => o.Side == side)
                .GroupBy(o => o.Price)
                .OrderBy(g => side == Side.Buy ? -g.Key : g.Key)
                .Select(g => new DepthLevel(g.Key, g.Sum(o => o.Remaining), g.Count()))
                .ToList();
    }

    /// <summary>
    /// Decodes FsCheck's random integers into an order flow and runs it through the real book and
    /// the reference model side by side, calling <paramref name="check"/> after every step.
    /// Roughly: 1 in 8 owner cancels, 1 in 16 wrong-player cancels, 1 in 8 invalid requests,
    /// the rest valid limit orders (prices clustered around 100 so they cross) and market orders.
    /// </summary>
    private static void Run(int[] ops, Action<OrderBook, Step, ReferenceModel> check)
    {
        var book = new OrderBook("INV", MaxQuantity);
        var model = new ReferenceModel();

        foreach (var raw in ops ?? [])
        {
            var x = Mix((uint)raw);
            var player = Players[(int)(x % (uint)Players.Length)];
            var kind = (x >> 4) & 15;
            var before = Fingerprint(book, model);
            var makerSequences = model.Resting.ToDictionary(o => o.Id, o => o.Sequence);
            var makerOwners = new Dictionary<long, string>(model.Owners);

            Step step;
            if (kind <= 2 && model.AllAcceptedIds.Count > 0)
            {
                var target = model.AllAcceptedIds[(int)((x >> 8) % (uint)model.AllAcceptedIds.Count)];
                var owner = model.Owners[target];
                var byOwner = kind != 2;
                var canceller = byOwner ? owner : Players.First(p => p != owner);
                var wasResting = model.Resting.Any(o => o.Id == target);

                var cancelled = book.Cancel(target, canceller);
                if (cancelled)
                {
                    model.Cancel(target);
                }

                step = new CancelStep(target, canceller, byOwner, wasResting, cancelled, before, makerSequences, makerOwners);
                if (byOwner)
                {
                    cancelled.ShouldBe(wasResting, "an owner's cancel succeeds exactly when the order is resting");
                }
            }
            else if (kind is 3 or 4)
            {
                var request = InvalidRequest(x, player);
                var actual = book.Submit(request);
                model.Reject();
                step = new SubmitStep(request, true, null, actual, before, makerSequences, makerOwners);
            }
            else
            {
                var side = ((x >> 8) & 1) == 0 ? Side.Buy : Side.Sell;
                var quantity = 1 + (long)((x >> 9) % (uint)MaxQuantity);
                var request = ((x >> 16) & 7) == 0
                    ? OrderRequest.Market(player, side, quantity)
                    : OrderRequest.Limit(player, side, 95 + (long)((x >> 19) % 11), quantity);

                var expected = model.Submit(request);
                var actual = book.Submit(request);
                step = new SubmitStep(request, false, expected, actual, before, makerSequences, makerOwners);
            }

            check(book, step, model);
        }
    }

    private static OrderRequest InvalidRequest(uint x, string player)
    {
        var side = ((x >> 8) & 1) == 0 ? Side.Buy : Side.Sell;
        return ((x >> 9) % 12) switch
        {
            0 => OrderRequest.Limit(player, side, 100, 0),
            1 => OrderRequest.Limit(player, side, 100, -1 - (long)((x >> 13) % 1000)),
            2 => OrderRequest.Limit(player, side, 100, MaxQuantity + 1 + (long)((x >> 13) % 1000)),
            3 => OrderRequest.Market(player, side, long.MaxValue),
            4 => OrderRequest.Limit(player, side, 0, 5),
            5 => OrderRequest.Limit(player, side, -(long)((x >> 13) % 1000) - 1, 5),
            6 => new OrderRequest(player, side, OrderType.Limit, 5, null),
            7 => new OrderRequest(player, side, OrderType.Market, 5, 100),
            8 => OrderRequest.Limit("", side, 100, 5),
            9 => OrderRequest.Limit("   ", side, 100, 5),
            10 => OrderRequest.Limit(player, (Side)(2 + ((x >> 13) % 50)), 100, 5),
            _ => new OrderRequest(player, side, (OrderType)(2 + ((x >> 13) % 50)), 5, 100),
        };
    }

    /// <summary>Everything observable about the book, so "nothing changed" can be one string comparison.</summary>
    private static string Fingerprint(OrderBook book, ReferenceModel model)
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"seq={book.LastSequence} open={book.OpenOrderCount} bid={book.BestBid} ask={book.BestAsk}|");

        var snapshot = book.GetSnapshot(depth: int.MaxValue);
        foreach (var level in snapshot.Bids)
        {
            text.Append(CultureInfo.InvariantCulture, $"B{level.Price}:{level.Quantity}x{level.OrderCount};");
        }

        foreach (var level in snapshot.Asks)
        {
            text.Append(CultureInfo.InvariantCulture, $"A{level.Price}:{level.Quantity}x{level.OrderCount};");
        }

        foreach (var id in model.AllAcceptedIds)
        {
            if (book.FindOrder(id) is { } order)
            {
                text.Append(CultureInfo.InvariantCulture, $"#{id}={order.Remaining}@{order.Price}/{order.Sequence};");
            }
        }

        return text.ToString();
    }

    private static uint Mix(uint x)
    {
        x ^= x >> 16;
        x *= 0x7FEB352DU;
        x ^= x >> 15;
        x *= 0x846CA68BU;
        x ^= x >> 16;
        return x;
    }
}
