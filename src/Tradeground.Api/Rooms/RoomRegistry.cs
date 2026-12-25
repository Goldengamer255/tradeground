using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using Tradeground.Game;

namespace Tradeground.Api.Rooms;

/// <summary>
/// Holds all live Market Maker rooms in memory. Capped, and swept like Trade Through History's rooms:
/// without the sweep every room ever opened stayed in memory until the server restarted, so memory only
/// ever grew, and the container has half a gigabyte.
/// </summary>
/// <remarks>
/// Expired rooms are removed when a new room is opened (the only time the count can grow), so there is no
/// background timer to manage. A room still in use is never removed: every request to it pushes its expiry
/// back (see <see cref="RoomActor.ExpiresAt"/>). The counts and the add aren't one atomic step, so two
/// requests at the same instant can go one over a cap; that is harmless, and it keeps this lock-free.
/// </remarks>
public sealed class RoomRegistry(TimeProvider time)
{
    /// <summary>Hundreds of classrooms at once; each room is small, so this is about stopping runaway growth.</summary>
    public const int MaxRooms = 500;

    /// <summary>
    /// Rooms still trading that one client address can have open. A school with a few teachers hosting is
    /// far below it, and it takes 25 addresses to fill the server. Each room stays for up to 12 hours (any
    /// visit keeps it alive), so this share, not the expiry, is what stops a few scripts holding every room.
    /// </summary>
    public const int MaxOpenRoomsPerClient = 20;

    // No 0/O or 1/I/L, so codes are easy to read aloud in a classroom.
    private const string CodeAlphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
    private const int CodeLength = 6;

    private readonly ConcurrentDictionary<string, RoomActor> _rooms = new(StringComparer.OrdinalIgnoreCase);

    public int Count => _rooms.Count;

    /// <summary>
    /// Opens a room for <paramref name="owner"/> (a client address), or returns null with the reason in
    /// <paramref name="status"/>.
    /// </summary>
    public RoomActor? Create(GameMode mode, ulong seed, string owner, out RoomCreateStatus status)
    {
        SweepExpired();
        if (_rooms.Values.Count(r => r.Owner == owner && r.SettledAt is null) >= MaxOpenRoomsPerClient)
        {
            status = RoomCreateStatus.ClientLimit;
            return null;
        }

        // A finished round is only kept so players can read the results; a new room matters more.
        if (_rooms.Count >= MaxRooms && !RemoveOldestSettled())
        {
            status = RoomCreateStatus.ServerFull;
            return null;
        }

        while (true)
        {
            var code = RandomNumberGenerator.GetString(CodeAlphabet, CodeLength);
            var actor = new RoomActor(code, Secrets.NewToken(), new GameRoom(mode, seed), time.GetUtcNow(), owner);
            if (_rooms.TryAdd(code, actor))
            {
                status = RoomCreateStatus.Created;
                return actor;
            }

            // Extremely rare code collision: throw this actor away and try another code.
            _ = actor.DisposeAsync().AsTask();
        }
    }

    /// <summary>Finds a room, and counts the lookup as using it, which keeps it from being cleared away as idle.</summary>
    public bool TryGet(string code, [NotNullWhen(true)] out RoomActor? room)
    {
        if (!_rooms.TryGetValue(code, out room))
        {
            return false;
        }

        room.MarkUsed(time.GetUtcNow());
        return true;
    }

    private bool RemoveOldestSettled()
    {
        var oldest = _rooms.Values.Where(r => r.SettledAt is not null).MinBy(r => r.SettledAt);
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
                // Stops the room's worker. Nobody waits for it: the request goes on. A request that found
                // the room a moment earlier gets "busy" (503) rather than an error.
                _ = removed.DisposeAsync().AsTask();
            }
        }
    }
}

public static class Secrets
{
    /// <summary>128 random bits as hex: unguessable, so it can act as a bearer key.</summary>
    public static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    /// <summary>Constant-time comparison, so response timing can't leak how much of a key matched.</summary>
    public static bool Matches(string? provided, string expected) =>
        provided is not null &&
        CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.UTF8.GetBytes(provided),
            System.Text.Encoding.UTF8.GetBytes(expected));
}
