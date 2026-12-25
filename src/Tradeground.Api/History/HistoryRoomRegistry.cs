using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using Tradeground.Api.Rooms;
using Tradeground.Contracts;
using Tradeground.Game;
using Tradeground.Game.History;

namespace Tradeground.Api.History;

/// <summary>
/// Every live Trade Through History room, in memory. Capped, and swept: rooms that finished or were
/// never started are removed after a while, so memory can't grow forever.
/// </summary>
/// <remarks>
/// Three caps. The server-wide one protects memory. The per-client ones stop one script from taking every
/// room: without them, a single address opening a "friends" room every couple of seconds and never starting
/// it (those wait an hour before they are cleared) would fill all 500 in a quarter of an hour, and nobody
/// else could play. The counts and the add aren't one atomic step, so two requests at the same instant can
/// go one over a cap; that is harmless, and it keeps this lock-free.
/// </remarks>
public sealed class HistoryRoomRegistry(HistoryLibrary library, TimeProvider time)
{
    /// <summary>A small server runs a few hundred games at once comfortably; beyond that, ask people to wait.</summary>
    public const int MaxRooms = 500;

    /// <summary>
    /// Unfinished games (waiting in the lobby or being played) one client address can have open at once.
    /// A class of 30 behind one school address, each in a game and a few lobbies open, is well under it.
    /// A fifth of <see cref="MaxRooms"/>, so it takes several addresses to fill the server.
    /// </summary>
    public const int MaxOpenRoomsPerClient = 100;

    /// <summary>
    /// Of those, friends lobbies not started yet. A lobby waits an hour for its players, while a started
    /// game is over within ten minutes, so lobbies are the cheap way to hold rooms: without this, five
    /// addresses opening lobbies and never starting them could fill the server for an hour. A teacher
    /// opens one; a few classes behind one address open a few.
    /// </summary>
    public const int MaxLobbiesPerClient = 20;

    // Same alphabet as Market Maker: no 0/O or 1/I/L, so codes are easy to read out.
    private const string CodeAlphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
    private const int CodeLength = 6;

    private readonly ConcurrentDictionary<string, HistoryRoomActor> _rooms = new(StringComparer.OrdinalIgnoreCase);

    public int Count => _rooms.Count;

    /// <summary>
    /// Opens a room on a randomly picked scenario for <paramref name="owner"/> (a client address), or
    /// returns null with the reason in <paramref name="status"/>.
    /// </summary>
    public HistoryRoomActor? Create(HistoryMode mode, int minutes, long startingCash, ulong seed, string owner, out RoomCreateStatus status)
    {
        SweepExpired();
        var open = _rooms.Values.Where(r => r.Owner == owner && r.FinishedAt is null).ToList();
        if (open.Count >= MaxOpenRoomsPerClient
            || (mode == HistoryMode.Friends && open.Count(r => r.Mode == HistoryMode.Friends && r.StartedAt is null) >= MaxLobbiesPerClient))
        {
            status = RoomCreateStatus.ClientLimit;
            return null;
        }

        // Finished games are only kept so players can look at their results. When the server is full, a
        // new game matters more than an old result page, so the oldest finished game makes way.
        if (_rooms.Count >= MaxRooms && !RemoveOldestFinished())
        {
            status = RoomCreateStatus.ServerFull;
            return null;
        }

        var scenario = library.Pick(new DeterministicRandom(seed));
        while (true)
        {
            var code = RandomNumberGenerator.GetString(CodeAlphabet, CodeLength);
            var actor = new HistoryRoomActor(
                code,
                hostKey: Secrets.NewToken(),
                hostPlayerKey: Secrets.NewToken(),
                mode,
                minutes,
                new HistoryRoom(scenario, startingCash),
                time.GetUtcNow(),
                owner);

            if (_rooms.TryAdd(code, actor))
            {
                status = RoomCreateStatus.Created;
                return actor;
            }

            // Extremely rare code collision: throw this actor away and try another code.
            _ = actor.DisposeAsync().AsTask();
        }
    }

    public bool TryGet(string code, [NotNullWhen(true)] out HistoryRoomActor? room) => _rooms.TryGetValue(code, out room);

    private bool RemoveOldestFinished()
    {
        var oldest = _rooms.Values.Where(r => r.FinishedAt is not null).MinBy(r => r.FinishedAt);
        if (oldest is null || !_rooms.TryRemove(oldest.Code, out var removed))
        {
            return false;
        }

        _ = removed.DisposeAsync().AsTask();
        return true;
    }

    private void SweepExpired()
    {
        var now = time.GetUtcNow();
        foreach (var (code, room) in _rooms)
        {
            if (room.ExpiresAt < now && _rooms.TryRemove(code, out var removed))
            {
                // Stops the room's ticker and worker. Nobody waits for it: the request goes on.
                _ = removed.DisposeAsync().AsTask();
            }
        }
    }
}
