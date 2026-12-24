using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Tradeground.Contracts;

namespace Tradeground.Web.Services;

/// <summary>
/// The result of an account call. Like ApiResult, nothing throws; on top of that, form errors are kept
/// per field ("Password" -> "Passwords need at least 10 characters.") so each shows next to its box.
/// </summary>
public sealed record AccountResult<T>(bool Ok, HttpStatusCode Status, T? Data, string? Error, IReadOnlyDictionary<string, string> FieldErrors)
{
    public string? ErrorFor(string field) => FieldErrors.GetValueOrDefault(field);
}

/// <summary>
/// Calls to /api/account and /api/leaderboard. The sign-in cookie needs no code here: the app and the
/// API share one origin, so the browser attaches the cookie to these requests by itself, and the cookie
/// is HttpOnly, so no code in the page can read it.
/// </summary>
public sealed class AccountApi(HttpClient http)
{
    private static readonly TradegroundJsonContext Json = TradegroundJsonContext.Default;

    public Task<AccountResult<AccountStatus>> GetStatus() => Send(HttpMethod.Get, "api/account/status", Json.AccountStatus);

    public Task<AccountResult<AccountUser>> Register(RegisterRequest request) =>
        Send(HttpMethod.Post, "api/account/register", Json.AccountUser, JsonContent.Create(request, Json.RegisterRequest));

    public Task<AccountResult<AccountUser>> Login(LoginRequest request) =>
        Send(HttpMethod.Post, "api/account/login", Json.AccountUser, JsonContent.Create(request, Json.LoginRequest));

    public Task<AccountResult<string>> Logout() => Send(HttpMethod.Post, "api/account/logout", Json.String);

    public Task<AccountResult<PlayerDashboard>> GetDashboard() => Send(HttpMethod.Get, "api/account/dashboard", Json.PlayerDashboard);

    public Task<AccountResult<string>> Delete(string password) =>
        Send(HttpMethod.Delete, "api/account", Json.String, JsonContent.Create(new DeleteAccountRequest(password), Json.DeleteAccountRequest));

    public Task<AccountResult<HistoryLeaderboard>> GetHistoryLeaderboard(string? scenario = null) =>
        Send(HttpMethod.Get, scenario is null ? "api/leaderboard/history" : $"api/leaderboard/history?scenario={Uri.EscapeDataString(scenario)}", Json.HistoryLeaderboard);

    public Task<AccountResult<UpOrDownLeaderboard>> GetUpOrDownLeaderboard() =>
        Send(HttpMethod.Get, "api/leaderboard/up-or-down", Json.UpOrDownLeaderboard);

    private async Task<AccountResult<T>> Send<T>(HttpMethod method, string url, JsonTypeInfo<T> type, HttpContent? body = null)
    {
        using var request = new HttpRequestMessage(method, url) { Content = body };
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request);
        }
        catch (HttpRequestException)
        {
            return Failure<T>(0, "Can't reach the server. Check your connection and try again.");
        }

        using (response)
        {
            var text = await response.Content.ReadAsStringAsync();
            if (response.IsSuccessStatusCode)
            {
                var data = string.IsNullOrEmpty(text) ? default : JsonSerializer.Deserialize(text, type);
                return new AccountResult<T>(true, response.StatusCode, data, null, new Dictionary<string, string>());
            }

            return ReadProblem<T>(response.StatusCode, text);
        }
    }

    /// <summary>
    /// The API answers errors as ProblemDetails: { "detail": "..." } or, for forms,
    /// { "errors": { "Password": ["..."] } }. Field names are matched without regard to case.
    /// </summary>
    public static AccountResult<T> ReadProblem<T>(HttpStatusCode status, string text)
    {
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? detail = null;
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Object)
                {
                    foreach (var field in errors.EnumerateObject())
                    {
                        if (field.Value.ValueKind == JsonValueKind.Array && field.Value.GetArrayLength() > 0 &&
                            field.Value[0].GetString() is { Length: > 0 } message)
                        {
                            fields[field.Name] = message;
                        }
                    }
                }

                if (root.TryGetProperty("detail", out var d) && d.ValueKind == JsonValueKind.String)
                {
                    detail = d.GetString();
                }
            }
        }
        catch (JsonException)
        {
            // Not JSON: fall back to a message based on the status code.
        }

        var error = detail ?? fields.Values.FirstOrDefault() ?? status switch
        {
            HttpStatusCode.Unauthorized => "You're signed out. Sign in again.",
            HttpStatusCode.TooManyRequests => "Too many attempts. Wait a minute and try again.",
            HttpStatusCode.NotFound => "Accounts aren't available on this server.",
            _ => $"The server answered {(int)status}.",
        };
        return new AccountResult<T>(false, status, default, error, fields);
    }

    private static AccountResult<T> Failure<T>(HttpStatusCode status, string error) =>
        new(false, status, default, error, new Dictionary<string, string>());
}
