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
public sealed class HistoryRoomRegistry(HistoryLibrary library, TimeProvider time)
{
    /// <summary>A small server runs a few hundred games at once comfortably; beyond that, ask people to wait.</summary>
    public const int MaxRooms = 500;

    // Same alphabet as Market Maker: no 0/O or 1/I/L, so codes are easy to read out.
    private const string CodeAlphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
    private const int CodeLength = 6;

    private readonly ConcurrentDictionary<string, HistoryRoomActor> _rooms = new(StringComparer.OrdinalIgnoreCase);

    public int Count => _rooms.Count;

    /// <summary>Opens a room on a randomly picked scenario, or returns null if the server is full.</summary>
    public HistoryRoomActor? Create(HistoryMode mode, int minutes, long startingCash, ulong seed)
    {
        SweepExpired();
        if (_rooms.Count >= MaxRooms)
        {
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
                time.GetUtcNow());

            if (_rooms.TryAdd(code, actor))
            {
                return actor;
            }

            // Extremely rare code collision: throw this actor away and try another code.
            _ = actor.DisposeAsync().AsTask();
        }
    }

    public bool TryGet(string code, [NotNullWhen(true)] out HistoryRoomActor? room) => _rooms.TryGetValue(code, out room);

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
