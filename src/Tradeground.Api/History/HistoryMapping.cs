using Tradeground.Api.Endpoints;
using Tradeground.Contracts;
using Tradeground.Game.Charts;
using Tradeground.Game.History;
using GamePhase = Tradeground.Game.History.HistoryPhase;
using HistoryPhase = Tradeground.Contracts.HistoryPhase;

namespace Tradeground.Api.History;

/// <summary>
/// Turns a HistoryRoom into what a browser may see. This is the only place the scenario's identity
/// (market, dates, title, story, real prices) is read, and only once the game has finished.
/// </summary>
/// <remarks>Every method here must run on the room's worker: it reads the room's state.</remarks>
public static class HistoryMapping
{
    private const int RecentTradeCount = 30;

    public static HistoryRoomView ToView(this HistoryRoom room, HistoryRoomActor actor, DateTimeOffset now) => new(
        actor.Code,
        actor.Mode,
        room.Phase.ToContract(),
        actor.Minutes,
        room.StartingCash,
        room.WarmupCandles,
        room.PlayCandles,
        room.Played,
        room.Revealed.Select(ToView).ToList(),
        room.Price,
        room.Snapshot(),
        room.Tape.TakeLast(RecentTradeCount).Reverse().Select(t => t.ToPublic()).ToList(),
        room.Standings().Select(s => new HistoryStandingView(s.Seat.Name, s.Seat.IsBot, s.Value, s.Value - room.StartingCash)).ToList(),
        actor.MillisecondsLeft(now),
        room.Result is { } result ? ToView(result) : null);

    public static HistoryMeView ToMe(this HistoryRoom room, HistoryRoomActor actor, string playerKey)
    {
        var account = room.Account(playerKey);
        return new HistoryMeView(
            account.Seat.Name,
            playerKey == actor.HostPlayerKey,
            account.Cash,
            account.Units,
            account.Value,
            account.Value - room.StartingCash,
            account.Cash - account.ReservedCash,
            account.Units - account.ReservedUnits,
            account.MaxBuy,
            account.Orders.Select(o => o.ToView()).ToList(),
            account.Stops.Select(ToView).ToList(),
            account.Activity.Select(a => new HistoryActivityView(a.Sequence, a.Text)).ToList(),
            account.AverageCost,
            account.Fills.Select(f => new HistoryFillView(f.Sequence, f.CandleIndex, f.Side, f.Quantity, f.AveragePrice, f.ByStop)).ToList());
    }

    public static HistoryCandleEvent ToEvent(this HistoryRoom room, CandleStep step, HistoryRoomActor actor, DateTimeOffset now) =>
        new(step.Played, ToView(step.Candle), room.Price, room.Snapshot(), actor.MillisecondsLeft(now));

    public static HistoryStopView ToView(StopOrder stop) => new(stop.Id, stop.Quantity, stop.StopPrice);

    public static HistoryPhase ToContract(this GamePhase phase) => phase switch
    {
        GamePhase.Lobby => HistoryPhase.Lobby,
        GamePhase.Running => HistoryPhase.Running,
        GamePhase.Finished => HistoryPhase.Finished,
        _ => throw new ArgumentOutOfRangeException(nameof(phase)),
    };

    private static CandleView ToView(Candle c) => new(c.Open, c.High, c.Low, c.Close);

    private static HistoryResultsView ToView(HistoryResult result)
    {
        var scenario = result.Scenario;
        return new HistoryResultsView(
            result.Ranking.Select(r => new HistoryRankView(r.Rank, r.Seat.Name, r.Seat.IsBot, r.Cash, r.Units, r.Value, r.ProfitAndLoss)).ToList(),
            result.EndPrice,
            result.BuyAndHoldValue,
            new HistoryRevealView(
                scenario.Title,
                scenario.Story,
                scenario.Symbol,
                scenario.Name,
                scenario.Timeframe,
                scenario.PlayFrom,
                scenario.PlayTo,
                PriceIndex.FormatQuote(scenario.StartPrice, scenario.Decimals),
                PriceIndex.FormatQuote(scenario.Candles[^1].Close, scenario.Decimals),
                scenario.Source));
    }
}
