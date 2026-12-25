using Microsoft.Extensions.Time.Testing;
using Tradeground.Api.Accounts;
using Tradeground.Api.Charts;
using Tradeground.Contracts;
using Tradeground.Game.Charts;

namespace Tradeground.Api.Tests.Security;

/// <summary>
/// The in-memory stores that anyone can add to: Up or Down runs never refuse a player but can't be filled
/// by a few addresses, and the leaderboards are worked out at most twice a minute.
/// </summary>
public sealed class StoreLimitTests
{
    private static readonly ChartLibrary Charts = ChartLibrary.LoadBuiltIn();

    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 3, 1, 9, 0, 0, TimeSpan.Zero));

    [Fact]
    public void An_address_at_its_share_of_runs_loses_its_own_least_recently_used_run_and_nobody_elses()
    {
        var store = new ChartRunStore(Charts, _clock);
        var someoneElse = store.Start(1, "another school").Key;
        var oldest = store.Start(2, "script").Key;
        _clock.Advance(TimeSpan.FromSeconds(1));
        var stillPlaying = store.Start(3, "script").Key;
        for (var i = 2; i < ChartRunStore.MaxRunsPerClient; i++) // Two started above: exactly the share.
        {
            store.Start((ulong)i, "script");
        }

        // The run started second-oldest is still being played, so it was used more recently than the rest.
        _clock.Advance(TimeSpan.FromSeconds(1));
        Touch(store, stillPlaying).ShouldBeTrue();

        store.Start(999, "script");

        Touch(store, oldest).ShouldBeFalse("the address's least recently used run made way");
        Touch(store, stillPlaying).ShouldBeTrue();
        Touch(store, someoneElse).ShouldBeTrue("other addresses' runs are never touched");
        store.Count.ShouldBe(ChartRunStore.MaxRunsPerClient + 1);
    }

    [Fact]
    public void At_the_server_cap_a_new_player_still_gets_a_run_and_the_oldest_anywhere_makes_way()
    {
        var store = new ChartRunStore(Charts, _clock);
        var oldest = store.Start(0, "client 0").Key;
        _clock.Advance(TimeSpan.FromSeconds(1));
        for (var i = 1; i < ChartRunStore.MaxRuns; i++)
        {
            store.Start((ulong)i, $"client {i % 40}");
        }

        var (key, _) = store.Start(1, "a new student");

        Touch(store, key).ShouldBeTrue();
        Touch(store, oldest).ShouldBeFalse();
        store.Count.ShouldBe(ChartRunStore.MaxRuns);
    }

    [Fact]
    public async Task A_leaderboard_is_worked_out_once_and_kept_for_thirty_seconds()
    {
        var cache = new LeaderboardCache(_clock);
        var loads = 0;
        Task<UpOrDownLeaderboard> Load()
        {
            loads++;
            return Task.FromResult(new UpOrDownLeaderboard(20, []));
        }

        for (var i = 0; i < 50; i++)
        {
            await cache.GetAsync("up-or-down", Load);
        }

        loads.ShouldBe(1);

        _clock.Advance(LeaderboardCache.Lifetime - TimeSpan.FromSeconds(1));
        await cache.GetAsync("up-or-down", Load);
        loads.ShouldBe(1);

        _clock.Advance(TimeSpan.FromSeconds(2));
        await cache.GetAsync("up-or-down", Load);
        loads.ShouldBe(2, "a stale board is worked out again");
    }

    [Fact]
    public async Task Made_up_scenario_ids_cannot_grow_the_leaderboard_cache()
    {
        var cache = new LeaderboardCache(_clock);
        var loads = 0;
        Task<HistoryLeaderboard> Load(string id)
        {
            loads++;
            return Task.FromResult(new HistoryLeaderboard(id, []));
        }

        for (var i = 0; i < LeaderboardCache.MaxBoards + 100; i++)
        {
            var id = $"made-up-{i}";
            await cache.GetAsync($"history:{id}", () => Load(id));
        }

        // Boards past the cap are answered but not kept: asking for one again works it out again,
        // while one of the first boards is still kept.
        loads = 0;
        await cache.GetAsync("history:made-up-0", () => Load("made-up-0"));
        await cache.GetAsync($"history:made-up-{LeaderboardCache.MaxBoards + 50}", () => Load("late"));
        loads.ShouldBe(1);
    }

    private static bool Touch(ChartRunStore store, string key) => store.Use(key, run => run) is not null;
}
