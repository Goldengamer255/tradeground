using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Tradeground.Api.Data;

namespace Tradeground.Api.Accounts;

/// <summary>
/// Checks a display name whenever Identity creates or updates a user, alongside its own email and
/// password checks, so every rule comes back in one IdentityResult.
/// </summary>
/// <remarks>
/// Plain English letters, digits, spaces, dots, dashes and underscores only, starting and ending with
/// a letter or digit. Display names are public, and letters from other alphabets that look identical
/// (a Cyrillic "а" next to a Latin "a") would let someone copy another player's name.
/// </remarks>
public sealed partial class DisplayNameValidator(AppDbContext db) : IUserValidator<AppUser>
{
    public const string InvalidCode = "InvalidDisplayName";
    public const string TakenCode = "DuplicateDisplayName";

    [GeneratedRegex("^[A-Za-z0-9](?:[A-Za-z0-9 ._-]*[A-Za-z0-9])?$")]
    private static partial Regex Allowed();

    public static bool IsValid(string? name) =>
        name is { Length: >= AppUser.DisplayNameMinLength and <= AppUser.DisplayNameMaxLength } && Allowed().IsMatch(name);

    public async Task<IdentityResult> ValidateAsync(UserManager<AppUser> manager, AppUser user)
    {
        if (!IsValid(user.DisplayName))
        {
            return IdentityResult.Failed(new IdentityError
            {
                Code = InvalidCode,
                Description = $"Display names are {AppUser.DisplayNameMinLength} to {AppUser.DisplayNameMaxLength} characters: " +
                              "letters, numbers, spaces, dots, dashes or underscores, starting and ending with a letter or number.",
            });
        }

        // A friendly early answer. The unique index is what really guarantees it (two sign-ups at once).
        var normalized = AppUser.Normalize(user.DisplayName);
        var taken = await db.Users.AnyAsync(u => u.NormalizedDisplayName == normalized && u.Id != user.Id);
        return taken
            ? IdentityResult.Failed(new IdentityError { Code = TakenCode, Description = "That display name is taken. Try another." })
            : IdentityResult.Success;
    }
}
