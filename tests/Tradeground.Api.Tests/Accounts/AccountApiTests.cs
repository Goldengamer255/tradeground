using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tradeground.Api.Data;
using Tradeground.Api.Records;
using Tradeground.Contracts;
using static Tradeground.Api.Tests.Accounts.AccountsApp;

namespace Tradeground.Api.Tests.Accounts;

/// <summary>Accounts against a real PostgreSQL: sign-up, sign-in, the cookie, deletion and rate limits.</summary>
[Collection(PostgresCollection.Name)]
public sealed class AccountApiTests(PostgresFixture postgres)
{
    [DockerFact]
    public async Task Signing_up_signs_the_player_in_and_their_profile_shows_the_display_name()
    {
        await using var app = await postgres.StartAppAsync();
        using var browser = app.Browser();

        using var registered = await RegisterAsync(browser, "ana@example.com", "Ana Trades");
        var me = await browser.GetFromJsonAsync<AccountUser>("/api/account/me", Json);
        var status = await browser.GetFromJsonAsync<AccountStatus>("/api/account/status", Json);

        registered.StatusCode.ShouldBe(HttpStatusCode.Created);
        me.ShouldNotBeNull().DisplayName.ShouldBe("Ana Trades");
        me.Email.ShouldBe("ana@example.com");
        status.ShouldNotBeNull().Enabled.ShouldBeTrue();
        status.User.ShouldNotBeNull().DisplayName.ShouldBe("Ana Trades");
    }

    [DockerFact]
    public async Task Signing_out_and_back_in_works()
    {
        await using var app = await postgres.StartAppAsync();
        using var browser = app.Browser();
        (await RegisterAsync(browser, "ben@example.com", "Ben")).Dispose();

        using var logout = await browser.PostAsync(new Uri("/api/account/logout", UriKind.Relative), null);
        using var afterLogout = await browser.GetAsync(new Uri("/api/account/me", UriKind.Relative));
        using var login = await LoginAsync(browser, "BEN@example.com");
        using var afterLogin = await browser.GetAsync(new Uri("/api/account/me", UriKind.Relative));

        logout.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        afterLogout.StatusCode.ShouldBe(HttpStatusCode.Unauthorized, "an API answers 401, never a redirect to a login page");
        login.StatusCode.ShouldBe(HttpStatusCode.OK, "emails are matched without regard to case");
        afterLogin.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [DockerFact]
    public async Task A_wrong_password_an_unknown_email_and_a_locked_account_all_get_the_same_answer()
    {
        await using var app = await postgres.StartAppAsync();
        using var browser = app.Browser();
        (await RegisterAsync(browser, "cleo@example.com", "Cleo")).Dispose();
        using var guest = app.Browser();

        var wrongPassword = await ProblemAsync(await LoginAsync(guest, "cleo@example.com", "not my password"));
        var unknownEmail = await ProblemAsync(await LoginAsync(guest, "nobody@example.com", "not my password"));
        for (var i = 0; i < 4; i++)
        {
            (await LoginAsync(guest, "cleo@example.com", "still wrong")).Dispose();
        }

        var lockedEvenWithTheRightPassword = await ProblemAsync(await LoginAsync(guest, "cleo@example.com"));

        wrongPassword.Status.ShouldBe(401);
        wrongPassword.Detail.ShouldBe(Tradeground.Api.Accounts.AccountEndpoints.SignInFailed);
        unknownEmail.Detail.ShouldBe(wrongPassword.Detail, "the answer must not reveal which emails have accounts");
        lockedEvenWithTheRightPassword.Status.ShouldBe(401, "five wrong tries in a row lock the account");
        lockedEvenWithTheRightPassword.Detail.ShouldBe(wrongPassword.Detail);
    }

    [DockerFact]
    public async Task A_display_name_can_be_used_only_once_whatever_its_case()
    {
        await using var app = await postgres.StartAppAsync();
        using var first = app.Browser();
        using var second = app.Browser();

        (await RegisterAsync(first, "dee@example.com", "Dee_Trades")).Dispose();
        using var taken = await RegisterAsync(second, "someone@example.com", "dee_trades");

        taken.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var problem = (await taken.Content.ReadFromJsonAsync<ValidationProblemDetails>(Json)).ShouldNotBeNull();
        problem.Errors.ShouldContainKey("DisplayName");
    }

    [DockerFact]
    public async Task Bad_sign_ups_are_rejected_with_an_error_for_each_field()
    {
        await using var app = await postgres.StartAppAsync();
        using var browser = app.Browser();
        (await RegisterAsync(browser, "eve@example.com", "Eve")).Dispose();
        using var other = app.Browser();

        var shortPassword = await ErrorsAsync(await RegisterAsync(other, "new@example.com", "Newbie", "short"));
        var badName = await ErrorsAsync(await RegisterAsync(other, "new@example.com", "<script>"));
        var tooShortName = await ErrorsAsync(await RegisterAsync(other, "new@example.com", "ab"));
        var sameEmail = await ErrorsAsync(await RegisterAsync(other, "EVE@example.com", "Another Eve"));
        var notAnEmail = await ErrorsAsync(await RegisterAsync(other, "not-an-email", "Newbie"));

        shortPassword.ShouldContainKey("Password");
        badName.ShouldContainKey("DisplayName");
        tooShortName.ShouldContainKey("DisplayName");
        sameEmail["Email"].ShouldHaveSingleItem().ShouldContain("already exists");
        notAnEmail.ShouldContainKey("Email");
    }

    [DockerFact]
    public async Task The_sign_in_cookie_is_http_only_secure_and_never_sent_by_other_sites()
    {
        await using var app = await postgres.StartAppAsync();
        using var browser = app.Browser(keepCookies: false);

        using var registered = await RegisterAsync(browser, "flo@example.com", "Flo");

        var cookie = registered.Headers.GetValues("Set-Cookie").ShouldHaveSingleItem().ToLowerInvariant();
        cookie.ShouldStartWith("__host-tradeground=");
        cookie.ShouldContain("httponly");
        cookie.ShouldContain("secure");
        cookie.ShouldContain("samesite=strict");
        cookie.ShouldContain("path=/");
        cookie.ShouldContain("expires=", customMessage: "persistent, so it survives closing the browser");
    }

    [DockerFact]
    public async Task Too_many_password_attempts_from_one_address_are_slowed_down()
    {
        await using var app = await postgres.StartAppAsync(passwordAttemptsPerMinute: 3);
        using var browser = app.Browser();

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 4; i++)
        {
            using var response = await LoginAsync(browser, "gus@example.com", "guessing");
            statuses.Add(response.StatusCode);
        }

        statuses.Take(3).ShouldAllBe(s => s == HttpStatusCode.Unauthorized);
        statuses[3].ShouldBe(HttpStatusCode.TooManyRequests);
    }

    [DockerFact]
    public async Task Deleting_an_account_needs_the_password_and_removes_everything_saved()
    {
        await using var app = await postgres.StartAppAsync();
        using var browser = app.Browser();
        (await RegisterAsync(browser, "hal@example.com", "Hal")).Dispose();
        var userId = await UserIdAsync(app, "hal@example.com");
        var records = app.Services.GetRequiredService<IGameRecords>();
        await records.RecordChartCallAsync(userId, ChartCall(true, 0));
        await records.RecordHistoryResultAsync(userId, HistoryGame("crash-2008", 1_000_000, 1_100_000, 900_000));

        using var wrong = await DeleteAsync(browser, "not my password");
        using var right = await DeleteAsync(browser, "correct horse battery");
        using var me = await browser.GetAsync(new Uri("/api/account/me", UriKind.Relative));
        using var stranger = app.Browser();
        using var login = await LoginAsync(stranger, "hal@example.com");

        wrong.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        right.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        me.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        login.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.Users.CountAsync()).ShouldBe(0);
        (await db.ChartCalls.CountAsync()).ShouldBe(0, "saved games go with the account");
        (await db.HistoryResults.CountAsync()).ShouldBe(0);
    }

    [DockerFact]
    public async Task The_dashboard_and_deleting_need_a_signed_in_player()
    {
        await using var app = await postgres.StartAppAsync();
        using var guest = app.Browser();

        using var dashboard = await guest.GetAsync(new Uri("/api/account/dashboard", UriKind.Relative));
        using var delete = await DeleteAsync(guest, "anything at all");
        var status = await guest.GetFromJsonAsync<AccountStatus>("/api/account/status", Json);

        dashboard.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        delete.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        status.ShouldNotBeNull().ShouldBe(new AccountStatus(true, null));
    }

    internal static ChartCallRecord ChartCall(bool? correct, int minute) =>
        new("BTCUSDT", new DateTimeOffset(2024, 3, 12, 4, 0, 0, TimeSpan.Zero), "15m", "Up", correct,
            new DateTimeOffset(2026, 1, 1, 0, minute, 0, TimeSpan.Zero));

    internal static HistoryResultRecord HistoryGame(string scenario, long start, long final, long buyAndHold, int minute = 0) =>
        new(scenario, "The 2008 crash", "Solo", 10, start, final, buyAndHold, 1, 1, new DateTimeOffset(2026, 1, 1, 12, minute, 0, TimeSpan.Zero));

    internal static async Task<string> UserIdAsync(AccountsApp app, string email)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Users.Where(u => u.NormalizedEmail == email.ToUpperInvariant()).Select(u => u.Id).SingleAsync();
    }

    private static async Task<HttpResponseMessage> DeleteAsync(HttpClient client, string password) =>
        await client.SendAsync(new HttpRequestMessage(HttpMethod.Delete, new Uri("/api/account", UriKind.Relative))
        {
            Content = JsonContent.Create(new DeleteAccountRequest(password), options: Json),
        });

    private static async Task<ProblemDetails> ProblemAsync(HttpResponseMessage response)
    {
        using (response)
        {
            return (await response.Content.ReadFromJsonAsync<ProblemDetails>(Json)).ShouldNotBeNull();
        }
    }

    private static async Task<IDictionary<string, string[]>> ErrorsAsync(HttpResponseMessage response)
    {
        using (response)
        {
            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            return (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(Json)).ShouldNotBeNull().Errors;
        }
    }
}
