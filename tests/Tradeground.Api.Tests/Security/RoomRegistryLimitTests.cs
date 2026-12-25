using Microsoft.Extensions.Time.Testing;
using Tradeground.Api.History;
using Tradeground.Api.Rooms;
using Tradeground.Contracts;
using Tradeground.Game;
using Tradeground.Game.History;

namespace Tradeground.Api.Tests.Security;

/// <summary>
/// Market Maker rooms are cleared away when finished or abandoned, and both games cap how many rooms the
/// server, and any one client, can hold.
/// </summary>
public sealed class RoomRegistryLimitTests
{
    private static readonly GameMode Dice = ModeCatalog.LoadBuiltIn().TryGet("trader-dice", out var mode)
        ? mode
        : throw new InvalidOperationException("trader-dice mode missing");

    private static readonly HistoryLibrary Library = HistoryLibrary.LoadBuiltIn();

    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 3, 1, 9, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task A_market_maker_room_is_cleared_away_30_minutes_after_the_round_ends()
    {
        var registry = new RoomRegistry(_clock);
        var room = Open(registry, "school");
        await room.Ask(r => r.Settle());
        room.MarkSettled(_clock.GetUtcNow());

        _clock.Advance(TimeSpan.FromMinutes(29));
        Open(registry, "someone else");
        registry.TryGet(room.Code, out _).ShouldBeTrue("results stay up for half an hour");

        _clock.Advance(TimeSpan.FromMinutes(2));
        Open(registry, "someone else");
        registry.TryGet(room.Code, out _).ShouldBeFalse();
    }

    [Fact]
    public void An_abandoned_market_maker_room_is_cleared_away_after_two_idle_hours()
    {
        var registry = new RoomRegistry(_clock);
        var room = Open(registry, "school");

        _clock.Advance(TimeSpan.FromHours(2) + TimeSpan.FromMinutes(1));
        Open(registry, "someone else");

        registry.TryGet(room.Code, out _).ShouldBeFalse();
    }

    [Fact]
    public void A_market_maker_room_in_use_is_never_cleared_away_as_idle()
    {
        var registry = new RoomRegistry(_clock);
        var room = Open(registry, "school");

        for (var i = 0; i < 4; i++)
        {
            _clock.Advance(TimeSpan.FromHours(1));
            registry.TryGet(room.Code, out _).ShouldBeTrue(); // Someone looks at the room every hour.
            Open(registry, "someone else");
        }

        registry.TryGet(room.Code, out _).ShouldBeTrue();
    }

    [Fact]
    public void No_market_maker_room_lives_longer_than_a_school_day_however_busy()
    {
        var registry = new RoomRegistry(_clock);
        var room = Open(registry, "school");

        for (var i = 0; i < 13; i++)
        {
            _clock.Advance(TimeSpan.FromHours(1));
            registry.TryGet(room.Code, out _);
        }

        Open(registry, "someone else");
        registry.TryGet(room.Code, out _).ShouldBeFalse();
    }

    [Fact]
    public void One_client_can_only_hold_its_share_of_market_maker_rooms()
    {
        var registry = new RoomRegistry(_clock);
        for (var i = 0; i < RoomRegistry.MaxOpenRoomsPerClient; i++)
        {
            Open(registry, "script");
        }

        registry.Create(Dice, 1, "script", out var status).ShouldBeNull();
        status.ShouldBe(RoomCreateStatus.ClientLimit);
        registry.Create(Dice, 1, "a real teacher", out status).ShouldNotBeNull();
        status.ShouldBe(RoomCreateStatus.Created);
    }

    [Fact]
    public async Task When_the_server_is_full_the_oldest_finished_market_maker_room_makes_way()
    {
        var registry = new RoomRegistry(_clock);
        var finished = Open(registry, "client 0");
        await finished.Ask(r => r.Settle());
        finished.MarkSettled(_clock.GetUtcNow());
        // Spread over just enough clients that none goes over its own share.
        var clients = RoomRegistry.MaxRooms / RoomRegistry.MaxOpenRoomsPerClient;
        for (var i = 1; i < RoomRegistry.MaxRooms; i++)
        {
            Open(registry, $"client {i % clients}");
        }

        var newRoom = registry.Create(Dice, 1, "late teacher", out var status);

        status.ShouldBe(RoomCreateStatus.Created);
        newRoom.ShouldNotBeNull();
        registry.TryGet(finished.Code, out _).ShouldBeFalse();
        registry.Count.ShouldBe(RoomRegistry.MaxRooms);

        registry.Create(Dice, 1, "later teacher", out status).ShouldBeNull("every room left is still being played");
        status.ShouldBe(RoomCreateStatus.ServerFull);
    }

    [Fact]
    public void One_client_can_only_hold_its_share_of_unfinished_history_games()
    {
        var registry = new HistoryRoomRegistry(Library, _clock);
        HistoryRoomActor? first = null;
        for (var i = 0; i < HistoryRoomRegistry.MaxOpenRoomsPerClient; i++)
        {
            var room = registry.Create(HistoryMode.Solo, 2, 1_000_000, (ulong)i, "script", out _).ShouldNotBeNull();
            room.MarkStarted(_clock.GetUtcNow()); // Solo games start straight away, as the endpoint does.
            first ??= room;
        }

        registry.Create(HistoryMode.Solo, 2, 1_000_000, 1, "script", out var status).ShouldBeNull();
        status.ShouldBe(RoomCreateStatus.ClientLimit);
        registry.Create(HistoryMode.Solo, 2, 1_000_000, 1, "a real student", out status).ShouldNotBeNull();

        // Finished games don't count: once one ends, the client can start another.
        first!.MarkFinished(_clock.GetUtcNow());
        registry.Create(HistoryMode.Solo, 2, 1_000_000, 1, "script", out status).ShouldNotBeNull();
        status.ShouldBe(RoomCreateStatus.Created);
    }

    [Fact]
    public void One_client_can_only_hold_a_few_friends_lobbies_that_never_start()
    {
        var registry = new HistoryRoomRegistry(Library, _clock);
        HistoryRoomActor? first = null;
        for (var i = 0; i < HistoryRoomRegistry.MaxLobbiesPerClient; i++)
        {
            var lobby = registry.Create(HistoryMode.Friends, 2, 1_000_000, (ulong)i, "script", out _).ShouldNotBeNull();
            first ??= lobby;
        }

        registry.Create(HistoryMode.Friends, 2, 1_000_000, 1, "script", out var status).ShouldBeNull();
        status.ShouldBe(RoomCreateStatus.ClientLimit);

        // Only lobbies are capped this tightly: the same client can still play solo, and others can host.
        registry.Create(HistoryMode.Solo, 2, 1_000_000, 1, "script", out status).ShouldNotBeNull();
        registry.Create(HistoryMode.Friends, 2, 1_000_000, 1, "a real teacher", out status).ShouldNotBeNull();

        // A lobby that starts is a game, not a lobby, so it makes space for another.
        first!.MarkStarted(_clock.GetUtcNow());
        registry.Create(HistoryMode.Friends, 2, 1_000_000, 1, "script", out status).ShouldNotBeNull();
        status.ShouldBe(RoomCreateStatus.Created);
    }

    [Fact]
    public void When_the_server_is_full_the_oldest_finished_history_game_makes_way()
    {
        var registry = new HistoryRoomRegistry(Library, _clock);
        var finished = registry.Create(HistoryMode.Solo, 2, 1_000_000, 0, "client 0", out _).ShouldNotBeNull();
        finished.MarkFinished(_clock.GetUtcNow());
        for (var i = 1; i < HistoryRoomRegistry.MaxRooms; i++)
        {
            registry.Create(HistoryMode.Solo, 2, 1_000_000, (ulong)i, $"client {i % 20}", out _).ShouldNotBeNull();
        }

        registry.Create(HistoryMode.Solo, 2, 1_000_000, 1, "late student", out var status).ShouldNotBeNull();

        status.ShouldBe(RoomCreateStatus.Created);
        registry.TryGet(finished.Code, out _).ShouldBeFalse();
        registry.Create(HistoryMode.Solo, 2, 1_000_000, 1, "later student", out status).ShouldBeNull();
        status.ShouldBe(RoomCreateStatus.ServerFull);
    }

    private static RoomActor Open(RoomRegistry registry, string owner) =>
        registry.Create(Dice, 42, owner, out _).ShouldNotBeNull();
}
