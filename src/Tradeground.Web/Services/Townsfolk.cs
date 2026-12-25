namespace Tradeground.Web.Services;

/// <summary>The four computer traders who live in Tradeground's town. Each has a look (see BotAvatar).</summary>
public enum BotKind
{
    HollyHolder,
    TrendTom,
    PanicPete,
    DipDana,
}

/// <summary>How a character feels right now. Changes their eyes, mouth and pose.</summary>
public enum BotMood
{
    Idle,
    Happy,
    Worried,
    Celebrating,
}

/// <summary>One townsperson: who they are and how they trade.</summary>
/// <param name="Strategy">The same rule the game's computer trader follows, in plain words.</param>
/// <param name="Personality">A line about them, for the home page.</param>
public sealed record Townsperson(BotKind Kind, string Name, string Strategy, string Personality);

/// <summary>
/// The characters' names and rules, for the pages that introduce them. The browser app can't use the
/// game project (it must never contain the game's secrets), so the descriptions are written here too.
/// They must match the computer traders in Tradeground.Game/History/ComputerTraders.cs.
/// </summary>
public static class Townsfolk
{
    public static readonly IReadOnlyList<Townsperson> All =
    [
        new(BotKind.HollyHolder, "Holly Holder",
            "Buys with all her money at the start and never sells.",
            "The calmest trader in town. Crashes, rallies, news: she just holds."),
        new(BotKind.TrendTom, "Trend Tom",
            "Owns the market while the price is above its 10-candle average, and sells when it drops below.",
            "Follows the line wherever it goes, cap on, eyes right."),
        new(BotKind.PanicPete, "Panic Pete",
            "Buys after three rises in a row, and panics out after an 8% drop from the top.",
            "Gets excited when prices rise and nervous when they fall. Very nervous."),
        new(BotKind.DipDana, "Dip Dana",
            "Buys after a 5% fall from the recent high, and sells once she is 5% up.",
            "Loves a dip. Goggles always on, ready to dive in when prices fall."),
    ];

    /// <summary>The character for a trader's name ("Holly Holder"), or null for people and anything else.</summary>
    public static BotKind? FromName(string? name) => name switch
    {
        "Holly Holder" => BotKind.HollyHolder,
        "Trend Tom" => BotKind.TrendTom,
        "Panic Pete" => BotKind.PanicPete,
        "Dip Dana" => BotKind.DipDana,
        _ => null,
    };
}

/// <summary>The town's buildings. Each game (and a few pages) lives in one; see Components/Building.razor.</summary>
public enum BuildingKind
{
    /// <summary>Your house: the dashboard.</summary>
    House,

    /// <summary>The weathervane tower: Up or Down.</summary>
    Tower,

    /// <summary>The clock-tower museum: Trade Through History.</summary>
    Museum,

    /// <summary>The exchange booth: Market Maker.</summary>
    Booth,

    /// <summary>The noticeboard: leaderboards.</summary>
    Board,

    /// <summary>The post office: contact.</summary>
    Post,
}

/// <summary>What just happened on the home page's example chart, for the townsfolk to react to.</summary>
public enum HeroMoment
{
    Calm,
    Rose,
    Fell,
    Won,
    Lost,
}
