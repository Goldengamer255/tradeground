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

/// <summary>A Market Maker room's actor, plus the room's code and the host's secret key.</summary>
public sealed class RoomActor(string code, string hostKey, GameRoom room, DateTimeOffset createdAt) : Actor<GameRoom>(room)
{
    public string Code { get; } = code;
    public string HostKey { get; } = hostKey;
    public DateTimeOffset CreatedAt { get; } = createdAt;
    public GameMode Mode { get; } = room.Mode;
}
