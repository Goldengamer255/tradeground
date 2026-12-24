using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Tradeground.Api.Accounts;
using Tradeground.Api.Data;
using Tradeground.Contracts;
using static Tradeground.Api.Tests.Accounts.AccountApiTests;
using static Tradeground.Api.Tests.Accounts.AccountsApp;

namespace Tradeground.Api.Tests.Accounts;

/// <summary>GET /api/account/dashboard against a real PostgreSQL, with calls and games saved straight into it.</summary>
[Collection(PostgresCollection.Name)]
public sealed class DashboardTests(PostgresFixture postgres)
{
    // The dashboard works out "today" from the real clock, so the saved calls are placed relative to it.
    // (A fake clock would also move the sign-in cookie's expiry, which the test browser checks against the real one.)
    // Whole seconds: PostgreSQL keeps microseconds, so a time with finer ticks wouldn't compare equal after a round trip.
    private static readonly DateTimeOffset Now = new(DateTimeOffset.UtcNow.Ticks / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond, TimeSpan.Zero);

    private static readonly DateOnly Today = DateOnly.FromDateTime(Now.UtcDateTime);

    [DockerFact]
    public async Task A_guest_gets_401()
    {
        await using var app = await postgres.StartAppAsync();
        using var guest = app.Browser();

        using var response = await guest.GetAsync(new Uri("/api/account/dashboard", UriKind.Relative));

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [DockerFact]
    public async Task A_new_player_gets_an_empty_dashboard_with_every_timeframe_listed()
    {
        await using var app = await postgres.StartAppAsync();
        using var player = app.Browser();
        (await RegisterAsync(player, "new@example.com", "Newbie")).Dispose();

        var dashboard = await GetDashboardAsync(player);

        var calls = dashboard.UpOrDown;
        calls.ShouldBe(calls with { Calls = 0, Right = 0, Wrong = 0, Flat = 0, AccuracyPercent = null, CurrentStreak = 0, BestStreak = 0, CurrentDayStreak = 0, BestDayStreak = 0 });
        calls.ByTimeframe.Select(t => t.Key).ShouldBe(["1m", "15m", "30m", "1h", "4h"]);
        calls.ByTimeframe.ShouldAllBe(t => t.Calls == 0 && t.AccuracyPercent == null);
        calls.ByMarket.ShouldBeEmpty();
        calls.Activity.ShouldBeEmpty();
        calls.Rolling.ShouldBeEmpty();
        calls.Recent.ShouldBeEmpty();
        dashboard.TradeThroughHistory.ShouldBe(new HistoryDashboard(0, null, null, 0, null, dashboard.TradeThroughHistory.Previous));
        dashboard.TradeThroughHistory.Previous.ShouldBeEmpty();
        dashboard.Standing.ShouldBe(new LeaderboardStanding(null, 0, LeaderboardEndpoints.MinimumCalls, null, 0));
    }

    [DockerFact]
    public async Task Streaks_skip_flat_calls_and_accuracy_counts_only_decided_calls()
    {
        await using var app = await postgres.StartAppAsync();
        using var player = app.Browser();
        (await RegisterAsync(player, "ana@example.com", "Ana")).Dispose();
        var userId = await UserIdAsync(app, "ana@example.com");

        // Right, right, flat, right, wrong, right: the flat doesn't break the first run, so the best is 3.
        bool?[] outcomes = [true, true, null, true, false, true];
        await SeedCallsAsync(app, outcomes.Select((correct, i) => Call(userId, correct, Now.AddMinutes(-60 + i))));

        var calls = (await GetDashboardAsync(player)).UpOrDown;

        calls.ShouldBe(calls with { Calls = 6, Right = 4, Wrong = 1, Flat = 1, AccuracyPercent = 80.00m, CurrentStreak = 1, BestStreak = 3 });
        calls.Recent.Count.ShouldBe(6);
        calls.Recent[0].Correct.ShouldBe(true, "newest first: the last call was right");
        calls.Recent[1].Correct.ShouldBe(false);
    }

    [DockerFact]
    public async Task Accuracy_is_split_by_timeframe_in_game_order_and_by_market_most_played_first()
    {
        await using var app = await postgres.StartAppAsync();
        using var player = app.Browser();
        (await RegisterAsync(player, "bo@example.com", "Bo Trades")).Dispose();
        var userId = await UserIdAsync(app, "bo@example.com");
        var at = Now.AddHours(-2);
        await SeedCallsAsync(app, [
            Call(userId, true, at, "1h", "BTC/USDT"),
            Call(userId, true, at.AddMinutes(1), "1h", "BTC/USDT"),
            Call(userId, false, at.AddMinutes(2), "1h", "BTC/USDT"),
            Call(userId, null, at.AddMinutes(3), "1m", "BTC/USDT"),
            Call(userId, false, at.AddMinutes(4), "1h", "ETH/USDT"),
            Call(userId, true, at.AddMinutes(5), "4h", "ETH/USDT"),
            Call(userId, null, at.AddMinutes(6), "4h", "ETH/USDT"),
        ]);

        var calls = (await GetDashboardAsync(player)).UpOrDown;

        calls.ShouldBe(calls with { Calls = 7, Right = 3, Wrong = 2, Flat = 2, AccuracyPercent = 60.00m });
        calls.ByTimeframe.ShouldBe([
            new AccuracyGroup("1m", 1, 0, 0, null),
            new AccuracyGroup("15m", 0, 0, 0, null),
            new AccuracyGroup("30m", 0, 0, 0, null),
            new AccuracyGroup("1h", 4, 2, 2, 50.00m),
            new AccuracyGroup("4h", 2, 1, 0, 100.00m),
        ]);
        calls.ByMarket.ShouldBe([
            new AccuracyGroup("BTC/USDT", 4, 2, 1, 66.67m),
            new AccuracyGroup("ETH/USDT", 3, 1, 1, 50.00m),
        ]);
    }

    [DockerFact]
    public async Task Activity_counts_calls_per_utc_day_for_the_last_12_weeks_and_finds_day_streaks()
    {
        await using var app = await postgres.StartAppAsync();
        using var player = app.Browser();
        (await RegisterAsync(player, "cy@example.com", "Cyrus")).Dispose();
        var userId = await UserIdAsync(app, "cy@example.com");
        await SeedCallsAsync(app, [
            // Long ago: counts in the totals, but is before the calendar starts.
            Call(userId, true, At(Today.AddDays(-200), 10, 0)),

            // Five days running a month ago: the best run of days.
            ..Enumerable.Range(26, 5).Select(back => Call(userId, true, At(Today.AddDays(-back), 12, 0))),

            // The day before yesterday to today: the current run, 3 days. 23:30 and 00:30 fall on different UTC days.
            Call(userId, true, At(Today.AddDays(-2), 9, 0)),
            Call(userId, false, At(Today.AddDays(-2), 10, 0)),
            Call(userId, null, At(Today.AddDays(-1), 23, 30)),
            Call(userId, true, At(Today, 0, 30)),
        ]);

        var calls = (await GetDashboardAsync(player)).UpOrDown;

        calls.ActivityFrom.DayOfWeek.ShouldBe(DayOfWeek.Monday);
        calls.ActivityFrom.ShouldBe(StatsMath.CalendarStart(Today, DashboardEndpoint.CalendarWeeks));
        calls.ActivityTo.ShouldBe(Today);
        calls.Activity.ShouldBe([
            .. Enumerable.Range(26, 5).Reverse().Select(back => new ActivityDay(Today.AddDays(-back), 1, 1)),
            new ActivityDay(Today.AddDays(-2), 2, 1),
            new ActivityDay(Today.AddDays(-1), 1, 0),
            new ActivityDay(Today, 1, 1),
        ]);
        calls.CurrentDayStreak.ShouldBe(3);
        calls.BestDayStreak.ShouldBe(5);
        calls.Calls.ShouldBe(10, "the call before the calendar still counts");
    }

    [DockerFact]
    public async Task Rolling_accuracy_has_one_point_per_full_block_of_ten_decided_calls()
    {
        await using var app = await postgres.StartAppAsync();
        using var player = app.Browser();
        (await RegisterAsync(player, "dee@example.com", "Dee")).Dispose();
        var userId = await UserIdAsync(app, "dee@example.com");

        // 7 of the first 10 decided calls right, 4 of the next 10, then 3 more that don't fill a block.
        // A flat call after every third one: flats are left out of the blocks.
        var outcomes = new List<bool?>();
        var decided = Enumerable.Range(0, 23).Select(i => i < 10 ? i < 7 : i < 20 ? i < 14 : true).ToList();
        for (var i = 0; i < decided.Count; i++)
        {
            outcomes.Add(decided[i]);
            if (i % 3 == 2)
            {
                outcomes.Add(null);
            }
        }

        await SeedCallsAsync(app, outcomes.Select((correct, i) => Call(userId, correct, Now.AddMinutes(-100 + i))));

        var calls = (await GetDashboardAsync(player)).UpOrDown;

        calls.BlockSize.ShouldBe(10);
        calls.Rolling.ShouldBe([new AccuracyBlock(1, 10, 7, 70.00m), new AccuracyBlock(11, 20, 4, 40.00m)]);
    }

    [DockerFact]
    public async Task Previous_games_come_newest_first_with_returns_against_buy_and_hold()
    {
        await using var app = await postgres.StartAppAsync();
        using var player = app.Browser();
        (await RegisterAsync(player, "eve@example.com", "Eve")).Dispose();
        var userId = await UserIdAsync(app, "eve@example.com");
        await SeedGamesAsync(app, [
            // +10%, buy and hold +5%: beaten. First of one, which says nothing, so it isn't the best finish.
            Game(userId, "rally", 1_000_000, 1_100_000, 1_050_000, "Solo", 1, 1, minute: 1),
            // −20%, buy and hold −10%: not beaten. Second of four: the best finish against other players.
            Game(userId, "crash", 1_000_000, 800_000, 900_000, "Friends", 2, 4, minute: 2),
            // +3%, buy and hold 0%: beaten. Third of three.
            Game(userId, "chop", 1_000_000, 1_030_000, 1_000_000, "Bots", 3, 3, minute: 3),
        ]);

        var history = (await GetDashboardAsync(player)).TradeThroughHistory;

        history.ShouldBe(new HistoryDashboard(3, 10.00m, -2.33m, 2, 2, history.Previous));
        history.Previous.Select(g => g.ScenarioId).ShouldBe(["chop", "crash", "rally"]);
        history.Previous[1].ShouldBe(new PreviousGame(
            "crash", "Scenario crash", "Friends", 10, 1_000_000, 800_000, -20.00m, -10.00m, 2, 4, Now.AddHours(-1).AddMinutes(2)));
    }

    [DockerFact]
    public async Task The_player_sees_their_place_on_each_leaderboard_in_the_boards_own_order()
    {
        await using var app = await postgres.StartAppAsync();
        using var ana = app.Browser();
        (await RegisterAsync(ana, "ana@example.com", "Ana")).Dispose();
        var anaId = await UserIdAsync(app, "ana@example.com");
        var bo = await SignUpAsync(app, "bo@example.com", "Bob");
        var cy = await SignUpAsync(app, "cy@example.com", "Cyd");
        var dee = await SignUpAsync(app, "dee@example.com", "Dee");
        var eve = await SignUpAsync(app, "eve@example.com", "Eve");

        // Ana 15 of 20 (75%). Bob also 15 of 20: tied, so the names decide and Ana comes first.
        // Cyd 30 of 40 (75% too, over more calls: ahead). Dee 16 of 20 (80%: ahead). Eve is right 10 of 10,
        // but that is too few calls to be ranked.
        await SeedCallsAsync(app, [
            .. Calls(anaId, right: 15, decided: 20),
            .. Calls(bo, right: 15, decided: 20),
            .. Calls(cy, right: 30, decided: 40),
            .. Calls(dee, right: 16, decided: 20),
            .. Calls(eve, right: 10, decided: 10),
        ]);

        // Ana's best is +10% from one game. Bob also +10%, from two games: ahead. Cyd +25%: ahead.
        await SeedGamesAsync(app, [
            Game(anaId, "rally", 1_000_000, 1_100_000, 1_000_000, "Solo", 1, 1),
            Game(bo, "rally", 1_000_000, 1_100_000, 1_000_000, "Solo", 1, 1),
            Game(bo, "crash", 1_000_000, 900_000, 1_000_000, "Solo", 1, 1),
            Game(cy, "rally", 1_000_000, 1_250_000, 1_000_000, "Solo", 1, 1),
        ]);

        var standing = (await GetDashboardAsync(ana)).Standing;

        standing.ShouldBe(new LeaderboardStanding(3, 4, 0, 3, 3));

        // The same places as the public boards show.
        var upOrDownBoard = (await ana.GetFromJsonAsync<UpOrDownLeaderboard>("/api/leaderboard/up-or-down", Json)).ShouldNotBeNull();
        var historyBoard = (await ana.GetFromJsonAsync<HistoryLeaderboard>("/api/leaderboard/history", Json)).ShouldNotBeNull();
        upOrDownBoard.Entries.Select(e => e.DisplayName).ShouldBe(["Dee", "Cyd", "Ana", "Bob"]);
        historyBoard.Entries.Single(e => e.DisplayName == "Ana").Rank.ShouldBe(3);
    }

    [DockerFact]
    public async Task A_player_not_yet_on_the_up_or_down_board_is_told_how_many_calls_it_takes()
    {
        await using var app = await postgres.StartAppAsync();
        using var player = app.Browser();
        (await RegisterAsync(player, "fin@example.com", "Fin")).Dispose();
        var userId = await UserIdAsync(app, "fin@example.com");

        // Five decided calls and a flat one: flats don't count towards the 20.
        await SeedCallsAsync(app, [.. Calls(userId, right: 3, decided: 5), Call(userId, null, Now.AddMinutes(-1))]);

        var standing = (await GetDashboardAsync(player)).Standing;

        standing.ShouldBe(new LeaderboardStanding(null, 0, LeaderboardEndpoints.MinimumCalls - 5, null, 0));
    }

    private static async Task<PlayerDashboard> GetDashboardAsync(HttpClient player) =>
        (await player.GetFromJsonAsync<PlayerDashboard>("/api/account/dashboard", Json)).ShouldNotBeNull();

    private static DateTimeOffset At(DateOnly day, int hour, int minute) =>
        new(day.ToDateTime(new TimeOnly(hour, minute)), TimeSpan.Zero);

    private static ChartCallEntity Call(string userId, bool? correct, DateTimeOffset at, string timeframe = "15m", string symbol = "BTC/USDT") =>
        new()
        {
            UserId = userId,
            Symbol = symbol,
            MomentNow = new DateTimeOffset(2024, 3, 12, 4, 0, 0, TimeSpan.Zero),
            Timeframe = timeframe,
            Call = "Up",
            Correct = correct,
            At = at,
        };

    /// <summary><paramref name="decided"/> calls a minute apart, the first <paramref name="right"/> of them right.</summary>
    private static IEnumerable<ChartCallEntity> Calls(string userId, int right, int decided) =>
        Enumerable.Range(0, decided).Select(i => Call(userId, i < right, Now.AddDays(-1).AddMinutes(i)));

    private static HistoryResultEntity Game(
        string userId, string scenario, long start, long final, long buyAndHold, string mode, int rank, int players, int minute = 0) =>
        new()
        {
            UserId = userId,
            ScenarioId = scenario,
            ScenarioTitle = $"Scenario {scenario}",
            Mode = mode,
            Minutes = 10,
            StartingCash = start,
            FinalValue = final,
            BuyAndHoldValue = buyAndHold,
            Rank = rank,
            Players = players,
            FinishedAt = Now.AddHours(-1).AddMinutes(minute),
        };

    /// <summary>Saves rows straight into the database: much quicker than playing hundreds of charts.</summary>
    private static async Task SeedCallsAsync(AccountsApp app, IEnumerable<ChartCallEntity> calls)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.ChartCalls.AddRange(calls);
        await db.SaveChangesAsync();
    }

    private static async Task SeedGamesAsync(AccountsApp app, IEnumerable<HistoryResultEntity> games)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.HistoryResults.AddRange(games);
        await db.SaveChangesAsync();
    }

    private static async Task<string> SignUpAsync(AccountsApp app, string email, string displayName)
    {
        using var browser = app.Browser();
        using var response = await RegisterAsync(browser, email, displayName);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return await UserIdAsync(app, email);
    }
}
