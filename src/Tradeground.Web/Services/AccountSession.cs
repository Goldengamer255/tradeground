using Tradeground.Contracts;

namespace Tradeground.Web.Services;

/// <summary>
/// Who is signed in, shared by every page and the account menu. Asks the server once
/// (/api/account/status) and is updated after signing in, out or deleting the account; anything showing
/// the account listens to <see cref="Changed"/> and redraws.
/// </summary>
/// <remarks>
/// The browser never decides on its own that someone is signed in: this is only what the server said.
/// The server checks the cookie on every request, so a page that guesses wrong just gets a 401.
/// </remarks>
public sealed class AccountSession(AccountApi api)
{
    private Task? _loading;

    /// <summary>Whether the server has accounts at all. False until loaded, and if the server can't be reached.</summary>
    public bool Enabled { get; private set; }

    public AccountUser? User { get; private set; }

    public bool SignedIn => User is not null;

    public event Action? Changed;

    /// <summary>Loads the status the first time it is needed; later calls reuse that answer.</summary>
    public Task EnsureLoaded() => _loading ??= Reload();

    public async Task Reload()
    {
        var status = await api.GetStatus();
        Enabled = status.Ok && status.Data is { Enabled: true };
        User = status.Data?.User;
        Changed?.Invoke();
    }

    public async Task<AccountResult<AccountUser>> SignIn(string email, string password) =>
        Remember(await api.Login(new LoginRequest(email, password)));

    public async Task<AccountResult<AccountUser>> Register(string email, string password, string displayName) =>
        Remember(await api.Register(new RegisterRequest(email, password, displayName)));

    public async Task SignOut()
    {
        await api.Logout();
        Forget();
    }

    public async Task<AccountResult<string>> DeleteAccount(string password)
    {
        var result = await api.Delete(password);
        if (result.Ok)
        {
            Forget();
        }

        return result;
    }

    /// <summary>The server said "401": the cookie expired or the account was deleted elsewhere.</summary>
    public void Forget()
    {
        User = null;
        Changed?.Invoke();
    }

    private AccountResult<AccountUser> Remember(AccountResult<AccountUser> result)
    {
        if (result.Ok && result.Data is { } user)
        {
            User = user;
            Changed?.Invoke();
        }

        return result;
    }
}
