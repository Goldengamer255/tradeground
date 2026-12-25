using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tradeground.Api.Data;
using Tradeground.Api.Records;
using Tradeground.Contracts;
using static Tradeground.Api.Tests.Accounts.AccountApiTests;
using static Tradeground.Api.Tests.Accounts.AccountsApp;

namespace Tradeground.Api.Tests.Accounts;

/// <summary>Saving games for signed-in players and the leaderboards, against a real PostgreSQL. The dashboard has its own tests.</summary>
[Collection(PostgresCollection.Name)]
public sealed class SavedGamesTests(PostgresFixture postgres)
{
    [DockerFact]
    public async Task A_signed_in_players_chart_call_is_saved_and_a_guests_is_not()
    {
        await using var app = await postgres.StartAppAsync();
        using var player = app.Browser();
        using var guest = app.Browser();
        (await RegisterAsync(player, "ivy@example.com", "Ivy")).Dispose();

        await PlayOneChartAsync(player, Direction.Up);
        await PlayOneChartAsync(guest, Direction.Down);

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var saved = await db.ChartCalls.ToListAsync();
        var call = saved.ShouldHaveSingleItem("only the signed-in player's call is saved");
        call.UserId.ShouldBe(await UserIdAsync(app, "ivy@example.com"));
        call.Call.ShouldBe("Up");
        call.Timeframe.ShouldBe("1h");
        call.Symbol.ShouldEndWith("USDT");

        var dashboard = await player.GetFromJsonAsync<PlayerDashboard>("/api/account/dashboard", Json);
        var upOrDown = dashboard.ShouldNotBeNull().UpOrDown;
        upOrDown.Calls.ShouldBe(1);
        upOrDown.Recent.ShouldHaveSingleItem().Call.ShouldBe(Direction.Up);
    }

    [DockerFact]
    public async Task The_history_leaderboard_shows_each_players_best_return_and_can_show_one_scenario()
    {
        await using var app = await postgres.StartAppAsync();
        var records = app.Services.GetRequiredService<IGameRecords>();
        var lee = await SignUpAsync(app, "lee@example.com", "Lee");
        var mo = await SignUpAsync(app, "mo@example.com", "Moe");
        await records.RecordHistoryResultAsync(lee, HistoryGame("crash", 1_000_000, 1_250_000, 900_000));
        await records.RecordHistoryResultAsync(lee, HistoryGame("rally", 1_000_000, 1_050_000, 1_100_000));
        await records.RecordHistoryResultAsync(mo, HistoryGame("rally", 1_000_000, 1_150_000, 1_100_000));
        using var anyone = app.Browser();

        var overall = (await anyone.GetFromJsonAsync<HistoryLeaderboard>("/api/leaderboard/history", Json)).ShouldNotBeNull();
        var rally = (await anyone.GetFromJsonAsync<HistoryLeaderboard>("/api/leaderboard/history?scenario=rally", Json)).ShouldNotBeNull();

        overall.Entries.ShouldBe([new HistoryLeader(1, "Lee", 25.00m, 2), new HistoryLeader(2, "Moe", 15.00m, 1)]);
        rally.ScenarioId.ShouldBe("rally");
        rally.Entries.ShouldBe([new HistoryLeader(1, "Moe", 15.00m, 1), new HistoryLeader(2, "Lee", 5.00m, 1)]);
    }

    [DockerFact]
    public async Task The_up_or_down_leaderboard_ranks_accuracy_among_players_with_enough_calls()
    {
        await using var app = await postgres.StartAppAsync();
        var records = app.Services.GetRequiredService<IGameRecords>();
        var minimum = Tradeground.Api.Accounts.LeaderboardEndpoints.MinimumCalls;
        var steady = await SignUpAsync(app, "nia@example.com", "Steady Nia");
        var sharp = await SignUpAsync(app, "oz@example.com", "Sharp Oz");
        var lucky = await SignUpAsync(app, "pat@example.com", "Lucky Pat");

        // Steady: 60% right. Sharp: 75% right. Lucky: 100%, but too few calls to count. Flat calls don't count either.
        for (var i = 0; i < minimum; i++)
        {
            await records.RecordChartCallAsync(steady, ChartCall(i % 5 < 3, i));
            await records.RecordChartCallAsync(sharp, ChartCall(i % 4 != 0, i));
            await records.RecordChartCallAsync(sharp, ChartCall(null, i));
        }

        for (var i = 0; i < 5; i++)
        {
            await records.RecordChartCallAsync(lucky, ChartCall(true, i));
        }

        using var anyone = app.Browser();
        var board = (await anyone.GetFromJsonAsync<UpOrDownLeaderboard>("/api/leaderboard/up-or-down", Json)).ShouldNotBeNull();

        board.MinimumCalls.ShouldBe(minimum);
        board.Entries.ShouldBe([
            new UpOrDownLeader(1, "Sharp Oz", 75.00m, 15, minimum),
            new UpOrDownLeader(2, "Steady Nia", 60.00m, 12, minimum),
        ]);
    }

    [DockerFact]
    public async Task A_player_can_save_at_most_a_days_allowance_of_up_or_down_calls()
    {
        await using var app = await postgres.StartAppAsync();
        var records = app.Services.GetRequiredService<IGameRecords>();
        var quinn = await SignUpAsync(app, "quinn@example.com", "Quinn");
        var day = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        // A whole day's allowance, saved straight into the table (much faster than one call at a time).
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.ChartCalls.AddRange(Enumerable.Range(0, EfGameRecords.MaxChartCallsPerDay).Select(i => new ChartCallEntity
            {
                UserId = quinn,
                Symbol = "BTCUSDT",
                MomentNow = day,
                Timeframe = "1h",
                Call = "Up",
                Correct = true,
                At = day.AddSeconds(i * 10),
            }));
            await db.SaveChangesAsync();
        }

        await records.RecordChartCallAsync(quinn, ChartCall(true, 59) with { At = day.AddHours(23) });
        await records.RecordChartCallAsync(quinn, ChartCall(true, 0) with { At = day.AddDays(1) });

        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.ChartCalls.CountAsync(c => c.At < day.AddDays(1))).ShouldBe(EfGameRecords.MaxChartCallsPerDay, "past the allowance, a call isn't saved");
            (await db.ChartCalls.CountAsync(c => c.At >= day.AddDays(1))).ShouldBe(1, "a new UTC day starts a new allowance");
        }
    }

    [DockerFact]
    public async Task A_player_can_save_at_most_a_days_allowance_of_history_games()
    {
        await using var app = await postgres.StartAppAsync();
        var records = app.Services.GetRequiredService<IGameRecords>();
        var rae = await SignUpAsync(app, "rae@example.com", "Rae");
        var game = HistoryGame("rally", 1_000_000, 1_100_000, 1_050_000);

        for (var i = 0; i < EfGameRecords.MaxHistoryResultsPerDay + 5; i++)
        {
            await records.RecordHistoryResultAsync(rae, game with { FinishedAt = game.FinishedAt.AddSeconds(i) });
        }

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.HistoryResults.CountAsync(r => r.UserId == rae)).ShouldBe(EfGameRecords.MaxHistoryResultsPerDay);
    }

    private static async Task<string> SignUpAsync(AccountsApp app, string email, string displayName)
    {
        using var browser = app.Browser();
        using var response = await RegisterAsync(browser, email, displayName);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return await UserIdAsync(app, email);
    }

    private static async Task PlayOneChartAsync(HttpClient client, Direction direction)
    {
        using var start = await client.PostAsJsonAsync("/api/charts", new TimeframeRequest("1h"), Json);
        var started = (await start.Content.ReadFromJsonAsync<ChartStarted>(Json)).ShouldNotBeNull();
        using var call = new HttpRequestMessage(HttpMethod.Post, new Uri("/api/charts/mine/call", UriKind.Relative))
        {
            Content = JsonContent.Create(new CallRequest(direction, "1h"), options: Json),
        };
        call.Headers.Add(ApiHeaders.ChartKey, started.Key);
        using var called = await client.SendAsync(call);
        called.StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}
