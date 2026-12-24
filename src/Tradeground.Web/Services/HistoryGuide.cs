using Tradeground.Contracts;

namespace Tradeground.Web.Services;

/// <summary>When Trade Through History's "How to play" guide may open by itself.</summary>
public static class HistoryGuide
{
    /// <summary>
    /// Only while nothing is ticking: on the setup page (no game yet, so <paramref name="phase"/> is
    /// null) or in a friends lobby. Once the market is open the clock is running, and a dialog that
    /// opens by itself would eat a first-timer's trading time; the "How to play" button stays for
    /// anyone who wants it.
    /// </summary>
    public static bool OpensByItself(HistoryPhase? phase) => phase is null or HistoryPhase.Lobby;
}
