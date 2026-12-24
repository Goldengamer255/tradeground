using Tradeground.Contracts;

namespace Tradeground.Web.Services;

/// <summary>This tab's seat in a Trade Through History room: the player key, plus the host key if it created the room.</summary>
public sealed record HistorySeat(string PlayerKey, string? HostKey);

/// <summary>
/// Seats live in sessionStorage: one per tab, so friends can share a computer, and a refresh keeps
/// the seat. Nothing else about the player is stored.
/// </summary>
public sealed class HistorySeats(BrowserStorage storage)
{
    private static string PlayerKey(string code) => $"tradeground.history.{code.ToUpperInvariant()}";

    private static string HostKey(string code) => $"tradeground.history.{code.ToUpperInvariant()}.host";

    public async Task<HistorySeat?> Find(string code) =>
        await storage.GetSession(PlayerKey(code)) is { Length: > 0 } player
            ? new HistorySeat(player, await storage.GetSession(HostKey(code)))
            : null;

    public async Task Save(HistorySeatView seat)
    {
        ArgumentNullException.ThrowIfNull(seat);
        await storage.SetSession(PlayerKey(seat.Code), seat.PlayerKey);
        await storage.SetSession(HostKey(seat.Code), seat.HostKey);
    }

    public async Task Forget(string code)
    {
        await storage.SetSession(PlayerKey(code), null);
        await storage.SetSession(HostKey(code), null);
    }
}
