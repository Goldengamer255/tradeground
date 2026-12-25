namespace Tradeground.Api.Rooms;

/// <summary>Why a room registry did or didn't open a new room.</summary>
public enum RoomCreateStatus
{
    Created,

    /// <summary>The whole server is at its room cap, even after clearing out old rooms.</summary>
    ServerFull,

    /// <summary>This client already has its share of open rooms.</summary>
    ClientLimit,
}

/// <summary>
/// The answers for a room that couldn't be opened, shared by Market Maker and Trade Through History so
/// both say the same thing.
/// </summary>
public static class RoomCapacity
{
    public static IResult Refused(RoomCreateStatus status, HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);

        // Both are temporary: rooms finish and get cleared out, so tell the client when to try again.
        http.Response.Headers.RetryAfter = "60";
        return status == RoomCreateStatus.ClientLimit
            ? Results.Problem(
                title: "Too many open games",
                detail: "This connection already has a lot of games open. Finish some, or wait a few minutes for old ones to close, then try again.",
                statusCode: StatusCodes.Status429TooManyRequests)
            : Results.Problem(
                title: "Server full",
                detail: "Too many games are running right now. Try again in a few minutes.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
    }
}
