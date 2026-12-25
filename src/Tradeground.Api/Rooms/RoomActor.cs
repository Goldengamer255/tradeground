using System.Threading.Channels;
using Tradeground.Game;

namespace Tradeground.Api.Rooms;

public sealed class RoomBusyException() : Exception("The room is too busy. Try again.");

/// <summary>
/// The actor model: one room, one mailbox, one worker.
/// </summary>
/// <remarks>
/// Many HTTP requests arrive at the same time on different threads. Instead of locking the room,
/// each request drops a work item into a channel. A single loop takes items out one by one and
/// runs them against the room. Only that loop ever touches the room, so the game logic needs
/// no locks and every room processes orders in a strict, well-defined sequence.
/// The channel is bounded: if a flood of requests fills it, new ones fail fast with
/// RoomBusyException instead of growing memory without limit (backpressure).
/// Generic over the room type, so Market Maker's GameRoom and Trade Through History's HistoryRoom
/// share the same, tested concurrency code.
/// </remarks>
public class Actor<TRoom> : IAsyncDisposable
    where TRoom : class
{
    private const int MailboxCapacity = 1_000;

    private readonly TRoom _room;
    private readonly Channel<Action> _mailbox;
    private readonly Task _worker;

    public Actor(TRoom room)
    {
        _room = room;
        _mailbox = Channel.CreateBounded<Action>(new BoundedChannelOptions(MailboxCapacity)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait,
        });
        _worker = Task.Run(RunAsync);
    }

    /// <summary>Runs <paramref name="work"/> on the room's single worker and returns its result.</summary>
    public Task<T> Ask<T>(Func<TRoom, T> work)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);

        void Run()
        {
            try
            {
                completion.SetResult(work(_room));
            }
            catch (Exception ex)
            {
                completion.SetException(ex);
            }
        }

        if (!_mailbox.Writer.TryWrite(Run))
        {
            completion.SetException(new RoomBusyException());
        }

        return completion.Task;
    }

    public virtual async ValueTask DisposeAsync()
    {
        _mailbox.Writer.TryComplete();
        await _worker.ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }

    private async Task RunAsync()
    {
        await foreach (var item in _mailbox.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            item();
        }
    }
}

/// <summary>
/// A Market Maker room's actor, plus the room's code, the host's secret key, and what the registry needs
/// to know when the room can be cleared away.
/// </summary>
/// <remarks>
/// The times are written by requests on many threads, so they are stored as ticks in longs and read and
/// written with Volatile, like HistoryRoomActor's: a DateTimeOffset is too big to be written in one step,
/// so another thread could otherwise see half of an update.
/// </remarks>
public sealed class RoomActor : Actor<GameRoom>
{
    /// <summary>A room nobody has used for this long has been abandoned (a lesson is shorter than this).</summary>
    public static readonly TimeSpan IdleTimeout = TimeSpan.FromHours(2);

    /// <summary>How long the results stay up after the host ends the round.</summary>
    public static readonly TimeSpan KeepAfterSettling = TimeSpan.FromMinutes(30);

    /// <summary>The longest any room lives, however busy: a school day. Stops a room being kept alive forever.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(12);

    private long _lastUsedTicks;
    private long _settledAtTicks;

    public RoomActor(string code, string hostKey, GameRoom room, DateTimeOffset createdAt, string owner)
        : base(room)
    {
        Code = code;
        HostKey = hostKey;
        CreatedAt = createdAt;
        Owner = owner;
        Mode = room.Mode;
        _lastUsedTicks = createdAt.UtcTicks;
    }

    public string Code { get; }
    public string HostKey { get; }
    public DateTimeOffset CreatedAt { get; }

    /// <summary>The client address that opened the room (see ClientAddress), so one client can't hold every room.</summary>
    public string Owner { get; }

    public GameMode Mode { get; }

    public DateTimeOffset LastUsed => new(Volatile.Read(ref _lastUsedTicks), TimeSpan.Zero);

    public DateTimeOffset? SettledAt => Volatile.Read(ref _settledAtTicks) is var ticks and > 0 ? new DateTimeOffset(ticks, TimeSpan.Zero) : null;

    /// <summary>
    /// When the cleanup may remove this room: 30 minutes after the round ends, or two hours after anyone
    /// last used it if it never ends, and never later than 12 hours after it was opened.
    /// </summary>
    public DateTimeOffset ExpiresAt
    {
        get
        {
            var expires = SettledAt is { } settled ? settled + KeepAfterSettling : LastUsed + IdleTimeout;
            var oldest = CreatedAt + MaxAge;
            return expires < oldest ? expires : oldest;
        }
    }

    public void MarkUsed(DateTimeOffset at) => Volatile.Write(ref _lastUsedTicks, at.UtcTicks);

    public void MarkSettled(DateTimeOffset at) => Volatile.Write(ref _settledAtTicks, at.UtcTicks);
}
