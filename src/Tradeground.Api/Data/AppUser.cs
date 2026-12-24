using Microsoft.AspNetCore.Identity;

namespace Tradeground.Api.Data;

/// <summary>
/// A player with an account. IdentityUser already holds the email, the password hash, the lockout
/// counters and so on; this adds the two things Tradeground needs on top.
/// </summary>
/// <remarks>
/// The email is private: it is only used to sign in and is never shown to other players. The display
/// name is public (leaderboards), so it is a separate field the player chooses.
/// </remarks>
public sealed class AppUser : IdentityUser
{
    public const int DisplayNameMinLength = 3;
    public const int DisplayNameMaxLength = 20;

    /// <summary>Shown on leaderboards, exactly as the player typed it.</summary>
    public string DisplayName { get; set; } = "";

    /// <summary>
    /// The display name in upper case, with a unique index. Comparing this instead of
    /// <see cref="DisplayName"/> means "Ana" and "ANA" count as the same name, so nobody can
    /// pass themselves off as someone else by changing the case. Identity does the same for emails.
    /// </summary>
    public string NormalizedDisplayName { get; set; } = "";

    public DateTimeOffset CreatedAt { get; set; }

    public static string Normalize(string displayName) => displayName.Trim().ToUpperInvariant();
}
