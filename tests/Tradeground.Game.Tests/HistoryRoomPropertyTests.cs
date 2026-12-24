using FsCheck.Xunit;
using Tradeground.Engine;
using Tradeground.Game.History;

namespace Tradeground.Game.Tests;

/// <summary>
/// The money rules of Trade Through History, checked on random markets and random players: whatever
/// anyone does, nothing is created or lost, nobody goes below zero, stops fire, and the book is never crossed.
/// </summary>
public sealed class HistoryRoomPropertyTests
{
    private const long Cash = 1_000_000;
    private static readonly string[] Players = ["p0", "p1", "p2"];

    [Property(MaxTest = 150)]
    public void Cash_and_units_are_conserved_and_players_never_go_negative(int[] ops, ulong seed, bool bots)
    {
        Play(ops, seed, bots, room =>
        {
            var accounts = Players.Length + 1 + (bots ? ComputerTrader.Roster.Count : 0);
            room.Ledger.TotalCash.ShouldBe(Cash * accounts, "cash only moves between accounts, the house included");
            room.Ledger.TotalPosition.ShouldBe(0, "every unit someone owns, the house sold");

            foreach (var seat in room.Seats)
            {
                var account = room.Account(seat.TraderId);
                account.Cash.ShouldBeGreaterThanOrEqualTo(0);
                account.Units.ShouldBeGreaterThanOrEqualTo(0, "long-only: nobody can sell what they don't own");
                account.Cash.ShouldBeGreaterThanOrEqualTo(account.ReservedCash, "open buys can always be paid for");
                account.Units.ShouldBeGreaterThanOrEqualTo(account.ReservedUnits, "open sells and stops can always be delivered");
            }
        });
    }

    [Property(MaxTest = 150)]
    public void Players_have_an_average_price_exactly_when_they_hold_units_and_marks_are_never_in_the_future(int[] ops, ulong seed)
    {
        Play(ops, seed, bots: false, room =>
        {
            foreach (var player in Players)
            {
                var account = room.Account(player);
                (account.AverageCost is not null).ShouldBe(account.Units > 0);
                account.Fills.ShouldAllBe(f => f.CandleIndex < room.Revealed.Count && f.Quantity > 0);
            }
        });
    }

    [Property(MaxTest = 150)]
    public void The_book_is_never_crossed(int[] ops, ulong seed, bool bots)
    {
        Play(ops, seed, bots, room =>
        {
            var book = room.Snapshot(int.MaxValue);
            if (book.Bids.Count > 0 && book.Asks.Count > 0)
            {
                book.Bids[0].Price.ShouldBeLessThan(book.Asks[0].Price);
            }
        });
    }

    [Property(MaxTest = 150)]
    public void After_every_candle_no_stop_is_left_at_or_above_the_close(int[] ops, ulong seed)
    {
        Play(ops, seed, bots: false, afterEachStep: _ => { }, afterEachCandle: room =>
        {
            foreach (var player in Players)
            {
                room.Account(player).Stops.ShouldAllBe(s => s.StopPrice < room.Price);
            }
        });
    }

    private static void Play(int[] ops, ulong seed, bool bots, Action<HistoryRoom> afterEachStep, Action<HistoryRoom>? afterEachCandle = null)
    {
        var room = new HistoryRoom(Scenarios.RandomWalk(seed), Cash);
        foreach (var player in Players)
        {
            room.Join(player, player);
        }

        if (bots)
        {
            room.AddBots();
        }

        room.Start();
        afterEachStep(room);

        var random = new DeterministicRandom(seed);
        foreach (var raw in ops ?? [])
        {
            if (room.Phase != HistoryPhase.Running)
            {
                break;
            }

            var trader = Players[random.Next(0, Players.Length)];
            var me = room.Account(trader);
            switch (Math.Abs(raw % 8))
            {
                case 0:
                    room.Advance();
                    if (room.Phase == HistoryPhase.Running)
                    {
                        afterEachCandle?.Invoke(room);
                    }

                    break;
                case 1:
                    room.Submit(OrderRequest.Market(trader, Side.Buy, random.Next(1, 150)));
                    break;
                case 2:
                    room.Submit(OrderRequest.Market(trader, Side.Sell, random.Next(1, 150)));
                    break;
                case 3:
                    room.Submit(OrderRequest.Limit(trader, random.Next(0, 2) == 0 ? Side.Buy : Side.Sell, room.Price + random.Next(-500, 501), random.Next(1, 100)));
                    break;
                case 4:
                    room.AddStop(trader, random.Next(1, 60), room.Price - random.Next(-100, 800));
                    break;
                case 5 when me.Orders.Count > 0:
                    room.Cancel(trader, me.Orders[random.Next(0, me.Orders.Count)].Id);
                    break;
                case 6 when me.Stops.Count > 0:
                    room.CancelStop(trader, me.Stops[random.Next(0, me.Stops.Count)].Id);
                    break;
                default:
                    room.Submit(OrderRequest.Market(trader, Side.Buy, Math.Max(1, room.AffordableBuy(trader))));
                    break;
            }

            afterEachStep(room);
        }
    }
}
