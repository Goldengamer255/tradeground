using Microsoft.AspNetCore.SignalR;
using Tradeground.Api.Endpoints;
using Tradeground.Api.Hubs;
using Tradeground.Api.Records;
using Tradeground.Api.Rooms;
using Tradeground.Contracts;
using Tradeground.Game.History;
using GamePhase = Tradeground.Game.History.HistoryPhase;

namespace Tradeground.Api.History;

/// <summary>
/// The game clock: once a room starts, plays one candle every (time limit / play candles), pushes it
/// to everyone watching, and at the end saves results for signed-in players.
/// </summary>
/// <remarks>
/// Time comes from the injected TimeProvider, so tests swap in a fake clock and play a six-minute game
/// instantly. Each candle is due at start + n x interval, worked out from the start every time rather
/// than "wait one interval", so a slow server never makes a game drift longer than its time limit.
/// </remarks>
public sealed partial class HistoryTicker(
    TimeProvider time,
    IHubContext<MarketHub> hub,
    IGameRecords records,
    ILogger<HistoryTicker> logger)
{
    public static string GroupFor(string code) => $"history:{code.ToUpperInvariant()}";

    /// <summary>Starts the room's clock in the background. The room must already be running.</summary>
    public void Start(HistoryRoomActor room) => _ = Task.Run(() => RunAsync(room));

    private async Task RunAsync(HistoryRoomActor room)
    {
        var started = room.StartedAt ?? throw new InvalidOperationException("Mark the room started before starting its clock.");
        var group = hub.Clients.Group(GroupFor(room.Code));

        try
        {
            for (var n = 1; n <= room.PlayCandles; n++)
            {
                var wait = started + (room.Interval * n) - time.GetUtcNow();
                if (wait > TimeSpan.Zero)
                {
                    await Task.Delay(wait, time, room.Stopping);
                }

                var tick = await AskWithRetry(room, r =>
                {
                    if (r.Phase != GamePhase.Running)
                    {
                        return null;
                    }

                    var step = r.Advance();
                    var now = time.GetUtcNow();
                    if (step.Finished)
                    {
                        // Marked here, on the worker, so no request can see "finished" with time still left.
                        room.MarkFinished(now);
                    }

                    return new Tick(
                        r.ToEvent(step, room, now),
                        step.Trades.Select(t => t.ToPublic()).ToList(),
                        step.Finished ? r.ToView(room, now) : null,
                        step.Finished ? ResultsToRecord(r, room, now) : []);
                });

                if (tick is null)
                {
                    return;
                }

                await group.SendAsync(HistoryEvents.CandleRevealed, tick.Candle, room.Stopping);
                if (tick.Trades.Count > 0)
                {
                    await group.SendAsync(HistoryEvents.TradesExecuted, tick.Trades, room.Stopping);
                }

                if (tick.Final is { } final)
                {
                    await group.SendAsync(HistoryEvents.Finished, final, room.Stopping);
                    _ = SaveResultsAsync(tick.Records);
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The room was cleaned up: nothing left to play.
        }
        catch (Exception ex)
        {
            // A bug here must not take the server down; the room just stops ticking.
            LogTickerFailed(ex, room.Code);
        }
    }

    /// <summary>
    /// The clock must never give up on a game. If the room's mailbox is full for a moment (a burst of
    /// requests), the candle waits a little and tries again instead of stopping the game for good.
    /// </summary>
    private async Task<T> AskWithRetry<T>(HistoryRoomActor room, Func<HistoryRoom, T> work)
    {
        while (true)
        {
            try
            {
                return await room.Ask(work);
            }
            catch (RoomBusyException)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(50), time, room.Stopping);
            }
        }
    }

    /// <summary>One result per signed-in person. Guests have no user id, and nothing is saved for them.</summary>
    private static List<(string UserId, HistoryResultRecord Record)> ResultsToRecord(HistoryRoom room, HistoryRoomActor actor, DateTimeOffset now)
    {
        var result = room.Result!;
        return result.Ranking
            .Where(r => r.Seat is { IsBot: false, UserId: not null })
            .Select(r => (r.Seat.UserId!, new HistoryResultRecord(
                result.Scenario.Id,
                result.Scenario.Title,
                actor.Mode.ToString(),
                actor.Minutes,
                room.StartingCash,
                r.Value,
                result.BuyAndHoldValue,
                r.Rank,
                result.Ranking.Count,
                now)))
            .ToList();
    }

    /// <summary>
    /// Runs after the game, off the room's worker: a slow or broken database must never hold up or
    /// break a game. Failures are logged and the game carries on regardless.
    /// </summary>
    private async Task SaveResultsAsync(IReadOnlyList<(string UserId, HistoryResultRecord Record)> results)
    {
        foreach (var (userId, record) in results)
        {
            try
            {
                await records.RecordHistoryResultAsync(userId, record);
            }
            catch (Exception ex)
            {
                LogRecordFailed(ex, record.ScenarioId);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The clock for history room {Code} stopped unexpectedly.")]
    private partial void LogTickerFailed(Exception ex, string code);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Couldn't save a Trade Through History result for scenario {ScenarioId}.")]
    private partial void LogRecordFailed(Exception ex, string scenarioId);

    private sealed record Tick(
        HistoryCandleEvent Candle,
        IReadOnlyList<PublicTrade> Trades,
        HistoryRoomView? Final,
        IReadOnlyList<(string UserId, HistoryResultRecord Record)> Records);
}
