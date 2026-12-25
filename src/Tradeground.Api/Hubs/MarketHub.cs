using Microsoft.AspNetCore.SignalR;
using Tradeground.Api.History;
using Tradeground.Api.Rooms;
using Tradeground.Api.Security;
using Tradeground.Contracts;
using Tradeground.Engine;

namespace Tradeground.Api.Hubs;

/// <summary>
/// Real-time channel. Clients subscribe to a room and the server pushes the events named in
/// <see cref="Contracts.MarketEvents"/>: book updates, trades, news, new players and the settlement.
/// </summary>
/// <remarks>
/// Connections and calls are capped per address by <see cref="HubLimitFilter"/>. Subscribing looks a room
/// up by its code, the same as the HTTP endpoints, so codes that don't exist count against the same
/// guess allowance (<see cref="CodeGuessLimiter"/>): the hub is no back door for guessing codes.
/// </remarks>
public sealed class MarketHub(RoomRegistry rooms, HistoryRoomRegistry historyRooms, CodeGuessLimiter guesses, TimeProvider time) : Hub
{
    public static string GroupFor(string code) => $"room:{code.ToUpperInvariant()}";

    /// <summary>Joins the room's broadcast group and returns the current book so the client starts in sync.</summary>
    public async Task<BookSnapshot> Subscribe(string code)
    {
        var client = RefuseGuessers();
        if (!rooms.TryGet(code, out var room))
        {
            throw Missed(client);
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, GroupFor(room.Code));
        return await room.Ask(r => r.Snapshot());
    }

    /// <summary>
    /// Joins a Trade Through History room's live updates and returns the room as it is now, so the
    /// client starts in sync. Separate groups from Market Maker, so neither game sees the other's events.
    /// </summary>
    public async Task<HistoryRoomView> SubscribeHistory(string code)
    {
        var client = RefuseGuessers();
        if (!historyRooms.TryGet(code, out var room))
        {
            throw Missed(client);
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, HistoryTicker.GroupFor(room.Code));
        return await room.Ask(r => r.ToView(room, time.GetUtcNow()));
    }

    /// <summary>Refuses an address that has used up its wrong codes; otherwise returns its key.</summary>
    private string RefuseGuessers()
    {
        var client = HubLimitFilter.ClientOf(Context);
        if (guesses.IsBlocked(client))
        {
            throw new HubException("Lots of room codes from this connection didn't match a room. Check the code and try again in a minute.");
        }

        return client;
    }

    /// <summary>Counts a code that matched no room, and returns the error to throw.</summary>
    private HubException Missed(string client)
    {
        guesses.RecordMiss(client);
        return new HubException("Room not found.");
    }
}
