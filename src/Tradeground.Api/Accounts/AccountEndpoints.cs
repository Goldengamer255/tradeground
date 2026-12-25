using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Tradeground.Api.Data;
using Tradeground.Api.Security;
using Tradeground.Contracts;

namespace Tradeground.Api.Accounts;

/// <summary>
/// Optional accounts: sign up, sign in, sign out, the player's dashboard and deleting everything.
/// </summary>
/// <remarks>
/// Written as plain minimal API endpoints rather than Identity's ready-made MapIdentityApi, so every rule
/// is visible here: what is checked, what each error says, and what is never revealed.
/// </remarks>
public static class AccountEndpoints
{
    public const int MinPasswordLength = 10;

    /// <summary>
    /// Long enough for any passphrase. A cap stops someone sending a megabyte "password" to make the
    /// server spend time hashing it.
    /// </summary>
    public const int MaxPasswordLength = 128;

    /// <summary>The longest email address the email standards allow.</summary>
    public const int MaxEmailLength = 254;

    /// <summary>The same answer for an unknown email, a wrong password and a locked account.</summary>
    public const string SignInFailed =
        "That email and password don't match an account. After 5 wrong tries in a row, an account is paused for 15 minutes.";

    /// <summary>
    /// Used when someone signs in with an email that has no account: the password is still checked
    /// against this throwaway hash, so the answer takes as long as a real wrong password. Otherwise the
    /// response time alone would reveal which emails have accounts.
    /// </summary>
    private static readonly string DecoyHash = new PasswordHasher<AppUser>().HashPassword(new AppUser(), Guid.NewGuid().ToString());

    public static IEndpointRouteBuilder MapAccountEndpoints(this IEndpointRouteBuilder app)
    {
        if (!app.ServiceProvider.GetRequiredService<AccountsFeature>().Enabled)
        {
            // No database: say so clearly, and keep the app working for guests.
            app.MapGet("/api/account/status", () => new AccountStatus(false, null));
            app.Map("/api/account/{**rest}", AccountsOff);
            app.Map("/api/leaderboard/{**rest}", AccountsOff);
            return app;
        }

        var account = app.MapGroup("/api/account");
        account.MapGet("/status", Status);
        account.MapPost("/register", Register).RequireRateLimiting(AccountSetup.PasswordAttemptsPolicy);
        account.MapPost("/login", Login).RequireRateLimiting(AccountSetup.PasswordAttemptsPolicy);
        account.MapPost("/logout", Logout);
        account.MapGet("/me", Me).RequireAuthorization();
        account.MapGet("/dashboard", DashboardEndpoint.Get).RequireAuthorization().RequireRateLimiting(RateLimits.DashboardPolicy);
        account.MapDelete("/", Delete).RequireAuthorization().RequireRateLimiting(AccountSetup.PasswordAttemptsPolicy);

        app.MapLeaderboardEndpoints();
        return app;
    }

    private static IResult AccountsOff() => Results.Problem(
        title: "Accounts are off",
        detail: "This server has no database, so accounts aren't available. Every game still works as a guest.",
        statusCode: StatusCodes.Status404NotFound);

    private static async Task<AccountStatus> Status(ClaimsPrincipal principal, UserManager<AppUser> users) =>
        new(true, await users.GetUserAsync(principal) is { } user ? ToView(user) : null);

    private static async Task<IResult> Register(RegisterRequest request, UserManager<AppUser> users, SignInManager<AppUser> signIn, TimeProvider time)
    {
        var email = request.Email?.Trim() ?? "";
        var displayName = request.DisplayName?.Trim() ?? "";
        var password = request.Password ?? "";

        var errors = new Dictionary<string, string[]>();
        if (email.Length is 0 or > MaxEmailLength)
        {
            errors[nameof(RegisterRequest.Email)] = ["Enter your email address."];
        }

        if (password.Length > MaxPasswordLength)
        {
            errors[nameof(RegisterRequest.Password)] = [$"Passwords can be at most {MaxPasswordLength} characters."];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var user = new AppUser
        {
            UserName = email,
            Email = email,
            DisplayName = displayName,
            NormalizedDisplayName = AppUser.Normalize(displayName),
            CreatedAt = time.GetUtcNow(),
        };

        // CreateAsync checks the email, the password rules and the display name (DisplayNameValidator),
        // hashes the password (PBKDF2, salted, many rounds) and saves the user. The password itself is never stored.
        IdentityResult result;
        try
        {
            result = await users.CreateAsync(user, password);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two sign-ups with the same name or email at the same instant: the unique index caught the second.
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["DisplayName"] = ["That display name or email was just taken. Try another."],
            });
        }

        if (!result.Succeeded)
        {
            return Results.ValidationProblem(ToFieldErrors(result.Errors));
        }

        await signIn.SignInAsync(user, isPersistent: true);
        return Results.Created("/api/account/me", ToView(user));
    }

    private static async Task<IResult> Login(LoginRequest request, UserManager<AppUser> users, SignInManager<AppUser> signIn, IPasswordHasher<AppUser> hasher)
    {
        var email = request.Email?.Trim() ?? "";
        var password = request.Password ?? "";
        if (email.Length is 0 or > MaxEmailLength || password.Length is 0 or > MaxPasswordLength)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                [email.Length == 0 ? nameof(LoginRequest.Email) : nameof(LoginRequest.Password)] = ["Enter your email and password."],
            });
        }

        var user = await users.FindByEmailAsync(email);
        if (user is null)
        {
            // Do the same slow work as a real check, then give the same answer (see DecoyHash).
            hasher.VerifyHashedPassword(new AppUser(), DecoyHash, password);
            return Results.Problem(title: "Sign-in failed", detail: SignInFailed, statusCode: StatusCodes.Status401Unauthorized);
        }

        // lockoutOnFailure counts wrong passwords and pauses the account after five in a row. A locked
        // account gets the same message as a wrong password, so the answer never confirms an account exists.
        var result = await signIn.PasswordSignInAsync(user, password, isPersistent: true, lockoutOnFailure: true);
        if (result.IsLockedOut)
        {
            // A locked account is refused before its password is checked, which would make this answer
            // much faster than the others and give away that the email has an account. Do the same work.
            hasher.VerifyHashedPassword(new AppUser(), DecoyHash, password);
        }

        return result.Succeeded
            ? Results.Ok(ToView(user))
            : Results.Problem(title: "Sign-in failed", detail: SignInFailed, statusCode: StatusCodes.Status401Unauthorized);
    }

    /// <summary>Removes the cookie. Fine to call when already signed out.</summary>
    private static async Task<IResult> Logout(SignInManager<AppUser> signIn)
    {
        await signIn.SignOutAsync();
        return Results.NoContent();
    }

    private static async Task<IResult> Me(ClaimsPrincipal principal, UserManager<AppUser> users, SignInManager<AppUser> signIn)
    {
        // A valid cookie for an account deleted elsewhere (another browser): sign this one out too.
        if (await users.GetUserAsync(principal) is not { } user)
        {
            await signIn.SignOutAsync();
            return Results.Unauthorized();
        }

        return Results.Ok(ToView(user));
    }

    /// <summary>
    /// Deletes the account and everything saved for it. The saved games go with it automatically: their
    /// foreign keys are ON DELETE CASCADE (see AppDbContext). Nothing is kept "just in case".
    /// </summary>
    private static async Task<IResult> Delete(
        [FromBody] DeleteAccountRequest request,
        ClaimsPrincipal principal,
        UserManager<AppUser> users,
        SignInManager<AppUser> signIn)
    {
        if (await users.GetUserAsync(principal) is not { } user)
        {
            return Results.Unauthorized();
        }

        // Ask for the password again: someone at an unattended, signed-in computer can't delete the account.
        // Wrong tries count towards the same lockout as signing in.
        var check = await signIn.CheckPasswordSignInAsync(user, request.Password ?? "", lockoutOnFailure: true);
        if (!check.Succeeded)
        {
            var message = check.IsLockedOut
                ? "Too many wrong passwords. Try again in 15 minutes."
                : "That password isn't right.";
            return Results.ValidationProblem(new Dictionary<string, string[]> { [nameof(DeleteAccountRequest.Password)] = [message] });
        }

        var result = await users.DeleteAsync(user);
        if (!result.Succeeded)
        {
            return Results.Problem("The account couldn't be deleted. Try again.", statusCode: StatusCodes.Status500InternalServerError);
        }

        await signIn.SignOutAsync();
        return Results.NoContent();
    }

    private static AccountUser ToView(AppUser user) => new(user.DisplayName, user.Email ?? "", user.CreatedAt);

    /// <summary>
    /// Sorts Identity's errors by form field, so the page can show each one next to its box. Identity
    /// talks about a "username"; here the username is the email, so those errors are reworded.
    /// </summary>
    private static Dictionary<string, string[]> ToFieldErrors(IEnumerable<IdentityError> errors) =>
        errors
            .Select(e => e.Code switch
            {
                // (form field, message to show under it)
                "DuplicateUserName" or "DuplicateEmail" =>
                    (nameof(RegisterRequest.Email), "An account with that email already exists. Sign in instead."),
                "InvalidUserName" or "InvalidEmail" =>
                    (nameof(RegisterRequest.Email), "That doesn't look like an email address."),
                DisplayNameValidator.InvalidCode or DisplayNameValidator.TakenCode =>
                    (nameof(RegisterRequest.DisplayName), e.Description),
                _ when e.Code.StartsWith("Password", StringComparison.Ordinal) =>
                    (nameof(RegisterRequest.Password), $"Passwords need at least {MinPasswordLength} characters. A few words together work well."),
                _ => ("", e.Description),
            })
            .GroupBy(e => e.Item1)
            .ToDictionary(g => g.Key, g => g.Select(e => e.Item2).Distinct().ToArray());
}
