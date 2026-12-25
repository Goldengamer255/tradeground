using Tradeground.Api.Rooms;
using Tradeground.Contracts;
using Tradeground.Game.History;

namespace Tradeground.Api.History;

/// <summary>
/// A Trade Through History room's actor (one mailbox, one worker), plus what the server needs around
/// the game: the code, the host's keys, the settings, and the game clock.
/// </summary>
/// <remarks>
/// The clock lives here and not in HistoryRoom, which stays pure: the room only knows "next candle",
/// never "what time is it". The few fields below are written by the ticker and read by requests on
/// other threads, so times are stored as ticks in longs and read with Volatile (a DateTimeOffset is
/// too big to be written in one step, so another thread could see half of an update).
/// </remarks>
public sealed class HistoryRoomActor : Actor<HistoryRoom>
{
    private readonly CancellationTokenSource _stopping = new();
    private long _startedAtTicks;
    private long _finishedAtTicks;

    public HistoryRoomActor(
        string code,
        string hostKey,
        string hostPlayerKey,
        HistoryMode mode,
        int minutes,
        HistoryRoom room,
        DateTimeOffset createdAt,
        string owner)
        : base(room)
    {
        Code = code;
        Owner = owner;
        HostKey = hostKey;
        HostPlayerKey = hostPlayerKey;
        Mode = mode;
        Minutes = minutes;
        CreatedAt = createdAt;
        PlayCandles = room.PlayCandles;
        StartingCash = room.StartingCash;

        // Seconds per candle = time limit / play candles: 2 minutes over 90 candles is 1.33 s each.
        Interval = TimeSpan.FromMinutes(minutes) / room.PlayCandles;
    }

    public string Code { get; }

    /// <summary>The client address that opened the room (see ClientAddress), so one client can't hold every room.</summary>
    public string Owner { get; }

    /// <summary>Proves the caller may start the game.</summary>
    public string HostKey { get; }

    /// <summary>The host's own seat, so their page can show the Start button.</summary>
    public string HostPlayerKey { get; }

    public HistoryMode Mode { get; }

    public int Minutes { get; }

    public int PlayCandles { get; }

    public long StartingCash { get; }

    public DateTimeOffset CreatedAt { get; }

    public TimeSpan Interval { get; }

    public TimeSpan Duration => Interval * PlayCandles;

    public DateTimeOffset? StartedAt => Read(ref _startedAtTicks);

    public DateTimeOffset? FinishedAt => Read(ref _finishedAtTicks);

    /// <summary>Cancelled when the room is cleaned up, which stops its ticker.</summary>
    public CancellationToken Stopping => _stopping.Token;

    /// <summary>When the cleanup may remove this room: an hour after it was opened if it never started, 30 minutes after it ends otherwise.</summary>
    public DateTimeOffset ExpiresAt =>
        FinishedAt is { } finished ? finished + TimeSpan.FromMinutes(30)
        : StartedAt is { } started ? started + Duration + TimeSpan.FromMinutes(30)
        : CreatedAt + TimeSpan.FromHours(1);

    public void MarkStarted(DateTimeOffset at) => Volatile.Write(ref _startedAtTicks, at.UtcTicks);

    public void MarkFinished(DateTimeOffset at) => Volatile.Write(ref _finishedAtTicks, at.UtcTicks);

    /// <summary>Milliseconds until the last candle: the whole time limit in the lobby, zero once finished.</summary>
    public long MillisecondsLeft(DateTimeOffset now)
    {
        if (FinishedAt is not null)
        {
            return 0;
        }

        var left = StartedAt is { } started ? started + Duration - now : Duration;
        return Math.Max(0, (long)left.TotalMilliseconds);
    }

    public override async ValueTask DisposeAsync()
    {
        // Cancelled but not disposed: the ticker may still read the token as it winds down, and a
        // token source without a timer holds nothing that needs releasing.
        await _stopping.CancelAsync();
        await base.DisposeAsync();
    }

    private static DateTimeOffset? Read(ref long ticks) =>
        Volatile.Read(ref ticks) is var value and > 0 ? new DateTimeOffset(value, TimeSpan.Zero) : null;
}
