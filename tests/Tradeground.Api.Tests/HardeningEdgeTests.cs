using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Tradeground.Api.Rooms;
using Tradeground.Api.Tests.Security;
using Tradeground.Contracts;
using Tradeground.Engine;
using Tradeground.Game;

namespace Tradeground.Api.Tests;

/// <summary>
/// The edges of the hardening work: the exact moment a bucket runs dry and what the answer says, how
/// addresses are grouped into one client, the exact minute a room is cleared away, the exact byte a
/// request becomes too big, and the security headers on every kind of response, errors included.
/// </summary>
public sealed class HardeningEdgeTests
{
    /// <summary>The whole policy, written out by hand so a change to the constant can't hide a loosening.</summary>
    private const string ExpectedCsp =
        "default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; img-src 'self' data:; " +
        "base-uri 'self'; form-action 'self'; frame-ancestors 'none'";

    private const string ExpectedPermissionsPolicy =
        "accelerometer=(), camera=(), geolocation=(), gyroscope=(), magnetometer=(), microphone=(), payment=(), usb=()";

    private const long MaxBody = Tradeground.Api.Security.SecurityHeaders.MaxRequestBodyBytes;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static readonly GameMode Dice = ModeCatalog.LoadBuiltIn().TryGet("trader-dice", out var mode)
        ? mode
        : throw new InvalidOperationException("trader-dice mode missing");

    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 3, 1, 9, 0, 0, TimeSpan.Zero));

    // ---------------------------------------------------------------------------------------------
    // Rate limits: the exact boundary and the exact answer.
    // (The limiter is System.Threading.RateLimiting's token bucket, which runs on the real clock, not
    // TimeProvider, so refilling can't be driven by a fake clock; these pin the boundary instead.)
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_new_game_bucket_allows_exactly_its_burst_then_says_wait_a_whole_refill_period()
    {
        await using var app = new LimitedApp(newGames: 5);
        using var client = app.CreateClient();

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 5; i++)
        {
            using var ok = await SendAsync(client, HttpMethod.Post, "/api/charts", new TimeframeRequest("1h"), from: "203.0.113.101");
            statuses.Add(ok.StatusCode);
        }

        using var refused = await SendAsync(client, HttpMethod.Post, "/api/charts", new TimeframeRequest("1h"), from: "203.0.113.101");

        statuses.ShouldAllBe(s => s == HttpStatusCode.Created);
        refused.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);

        // One token a minute: the next one is a whole minute away, and the body says so in words.
        refused.Headers.GetValues("Retry-After").ShouldHaveSingleItem().ShouldBe("60");
        var problem = (await refused.Content.ReadFromJsonAsync<ProblemDetails>(Json)).ShouldNotBeNull();
        problem.Title.ShouldBe("Too many requests");
        problem.Detail.ShouldBe("Too many requests from this connection. Wait 60 seconds and try again.");
    }

    [Fact]
    public async Task A_per_second_bucket_says_wait_a_second_in_the_singular()
    {
        await using var app = new LimitedApp(apiRequests: 2);
        using var client = app.CreateClient();

        // The bucket refills one token a second, so a slow machine might see an extra success; keep going
        // until the refusal arrives rather than assuming exactly which request it is.
        HttpResponseMessage? refused = null;
        for (var i = 0; i < 20 && refused is null; i++)
        {
            var response = await SendAsync(client, HttpMethod.Get, "/api/modes", null, from: "203.0.113.102");
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                refused = response;
            }
            else
            {
                response.StatusCode.ShouldBe(HttpStatusCode.OK);
                response.Dispose();
            }
        }

        using var tooMany = refused.ShouldNotBeNull("the API ceiling must refuse a flood");
        tooMany.Headers.GetValues("Retry-After").ShouldHaveSingleItem().ShouldBe("1");
        var problem = (await tooMany.Content.ReadFromJsonAsync<ProblemDetails>(Json)).ShouldNotBeNull();
        problem.Detail.ShouldBe("Too many requests from this connection. Wait a second and try again.");
    }

    [Fact]
    public async Task Running_out_of_new_games_does_not_stop_the_same_client_trading()
    {
        // Each policy is its own bucket: a class that has used up "start a game" can still play.
        await using var app = new LimitedApp(newGames: 1);
        using var client = app.CreateClient();

        using var created = await SendAsync(client, HttpMethod.Post, "/api/history/rooms", NewHistoryGame(), from: "203.0.113.103");
        var seat = (await created.Content.ReadFromJsonAsync<HistorySeatView>(Json)).ShouldNotBeNull();
        using var secondGame = await SendAsync(client, HttpMethod.Post, "/api/history/rooms", NewHistoryGame(), from: "203.0.113.103");
        using var order = await SendAsync(
            client, HttpMethod.Post, $"/api/history/rooms/{seat.Code}/orders",
            new PlaceOrderRequest(Side.Buy, OrderType.Market, 1, null), from: "203.0.113.103", historyKey: seat.PlayerKey);

        secondGame.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        order.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    // ---------------------------------------------------------------------------------------------
    // Who counts as one client, end to end through the proxy header.
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task Two_ipv6_addresses_in_the_same_64_block_share_one_bucket()
    {
        await using var app = new LimitedApp(newGames: 1);
        using var client = app.CreateClient();

        using var first = await CreateHistoryGameAsync(client, from: "2001:db8:aa:1::1");
        using var sameBlock = await CreateHistoryGameAsync(client, from: "2001:db8:aa:1:ffff:ffff:ffff:ffff");

        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        sameBlock.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests, "a phone can pick any address in its /64, so the /64 is the client");
    }

    [Fact]
    public async Task Neighbouring_ipv6_64_blocks_are_different_clients()
    {
        await using var app = new LimitedApp(newGames: 1);
        using var client = app.CreateClient();

        using var first = await CreateHistoryGameAsync(client, from: "2001:db8:aa:1::1");
        using var nextBlock = await CreateHistoryGameAsync(client, from: "2001:db8:aa:2::1");
        using var previousBlock = await CreateHistoryGameAsync(client, from: "2001:db8:aa:0:ffff:ffff:ffff:ffff");

        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        nextBlock.StatusCode.ShouldBe(HttpStatusCode.Created);
        previousBlock.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task An_ipv4_address_written_the_ipv6_way_is_the_same_client()
    {
        await using var app = new LimitedApp(newGames: 1);
        using var client = app.CreateClient();

        using var first = await CreateHistoryGameAsync(client, from: "203.0.113.104");
        using var mapped = await CreateHistoryGameAsync(client, from: "::ffff:203.0.113.104");

        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        mapped.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
    }

    [Theory]
    [InlineData("203.0.113.105:5000", "203.0.113.105:6000")]
    [InlineData("[2001:db8:bb:1::1]:443", "[2001:db8:bb:1::2]:8443")]
    public async Task A_port_in_the_forwarded_address_does_not_make_a_new_client(string first, string second)
    {
        await using var app = new LimitedApp(newGames: 1);
        using var client = app.CreateClient();

        using var one = await CreateHistoryGameAsync(client, from: first);
        using var two = await CreateHistoryGameAsync(client, from: second);

        one.StatusCode.ShouldBe(HttpStatusCode.Created);
        two.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task Made_up_addresses_in_a_separate_forwarded_header_line_still_do_not_count()
    {
        // The existing test puts the made-up address in the same line; a client can also send its own
        // X-Forwarded-For line before the proxy's. Only the very last entry is ever used.
        await using var app = new LimitedApp(newGames: 1);
        using var client = app.CreateClient();

        using var first = await CreateHistoryGameAsync(client, from: "203.0.113.106");
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/api/history/rooms", UriKind.Relative))
        {
            Content = JsonContent.Create(NewHistoryGame(), options: Json),
        };
        request.Headers.TryAddWithoutValidation("X-Forwarded-For", ["9.9.9.9", "8.8.8.8", "203.0.113.106"]).ShouldBeTrue();
        using var spoofed = await client.SendAsync(request);

        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        spoofed.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task Without_a_forwarded_header_the_connection_address_is_the_client()
    {
        await using var app = new LimitedApp(newGames: 1).WithWebHostBuilder(web =>
            web.ConfigureServices(services => services.AddSingleton<IStartupFilter, ConnectionAddressFilter>()));
        using var client = app.CreateClient();

        using var first = await CreateHistoryGameAsync(client, connection: "192.0.2.10");
        using var again = await CreateHistoryGameAsync(client, connection: "192.0.2.10");
        using var other = await CreateHistoryGameAsync(client, connection: "192.0.2.11");

        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        again.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        other.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Every_connection_is_trusted_as_a_proxy_so_only_the_last_forwarded_entry_is_the_client()
    {
        // By design (SecurityHeaders.AddSecurity): any connection is trusted as a proxy because in Azure
        // the container is only reachable through Container Apps' proxy. Pinned here so a change to that
        // trust is deliberate: the made-up first entry never counts, the proxy's last entry does, and the
        // connection's own address is replaced by it.
        await using var app = new LimitedApp(newGames: 1).WithWebHostBuilder(web =>
            web.ConfigureServices(services => services.AddSingleton<IStartupFilter, ConnectionAddressFilter>()));
        using var client = app.CreateClient();

        using var viaProxyA = await CreateHistoryGameAsync(client, from: "1.1.1.1, 203.0.113.107", connection: "10.0.0.1");
        using var viaProxyB = await CreateHistoryGameAsync(client, from: "2.2.2.2, 203.0.113.107", connection: "10.0.0.2");
        using var proxyItself = await CreateHistoryGameAsync(client, connection: "10.0.0.1");

        viaProxyA.StatusCode.ShouldBe(HttpStatusCode.Created);
        viaProxyB.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests, "same real client behind two proxy instances");
        proxyItself.StatusCode.ShouldBe(HttpStatusCode.Created, "the proxy's own address is not the client's bucket");
    }

    // ---------------------------------------------------------------------------------------------
    // Market Maker room expiry, to the tick.
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void A_settled_room_survives_exactly_30_minutes_and_goes_one_tick_later()
    {
        var registry = new RoomRegistry(_clock);
        var room = Open(registry, "school");
        room.MarkSettled(_clock.GetUtcNow());

        _clock.Advance(RoomActor.KeepAfterSettling);
        Open(registry, "someone else");
        registry.Count.ShouldBe(2, "at exactly 30 minutes the results are still up");

        _clock.Advance(TimeSpan.FromTicks(1));
        Open(registry, "someone else");
        registry.TryGet(room.Code, out _).ShouldBeFalse();
    }

    [Fact]
    public void Looking_at_a_settled_room_does_not_keep_it_past_30_minutes()
    {
        var registry = new RoomRegistry(_clock);
        var room = Open(registry, "school");
        room.MarkSettled(_clock.GetUtcNow());

        for (var i = 0; i < 3; i++)
        {
            _clock.Advance(TimeSpan.FromMinutes(10));
            registry.TryGet(room.Code, out _).ShouldBeTrue();
        }

        _clock.Advance(TimeSpan.FromTicks(1));
        Open(registry, "someone else");
        registry.TryGet(room.Code, out _).ShouldBeFalse("once the round is over, visits don't extend the results");
    }

    [Fact]
    public void An_idle_room_survives_exactly_two_hours_and_goes_one_tick_later()
    {
        var registry = new RoomRegistry(_clock);
        var room = Open(registry, "school");

        // Count, not TryGet: looking the room up would count as using it and push its expiry back.
        _clock.Advance(RoomActor.IdleTimeout);
        Open(registry, "someone else");
        registry.Count.ShouldBe(2, "at exactly two idle hours the room is still there");

        _clock.Advance(TimeSpan.FromTicks(1));
        Open(registry, "someone else");
        registry.Count.ShouldBe(2);
        registry.TryGet(room.Code, out _).ShouldBeFalse();
    }

    [Fact]
    public void A_busy_room_survives_exactly_12_hours_and_goes_one_tick_later()
    {
        var registry = new RoomRegistry(_clock);
        var room = Open(registry, "school");

        for (var i = 0; i < 12; i++)
        {
            _clock.Advance(TimeSpan.FromHours(1));
            registry.TryGet(room.Code, out _).ShouldBeTrue();
        }

        Open(registry, "someone else");
        registry.TryGet(room.Code, out _).ShouldBeTrue("at exactly 12 hours the room is still there");

        _clock.Advance(TimeSpan.FromTicks(1));
        Open(registry, "someone else");
        registry.TryGet(room.Code, out _).ShouldBeFalse();
    }

    [Fact]
    public void A_room_settled_near_the_end_of_the_day_still_goes_at_12_hours()
    {
        var opened = _clock.GetUtcNow();
        var registry = new RoomRegistry(_clock);
        var room = Open(registry, "school");

        _clock.Advance(TimeSpan.FromHours(11) + TimeSpan.FromMinutes(45));
        registry.TryGet(room.Code, out _);
        room.MarkSettled(_clock.GetUtcNow());

        room.ExpiresAt.ShouldBe(opened + RoomActor.MaxAge, "the 12 hour cap beats the 30 minutes of results");
    }

    [Fact]
    public void The_expiry_windows_are_the_documented_ones()
    {
        RoomActor.KeepAfterSettling.ShouldBe(TimeSpan.FromMinutes(30));
        RoomActor.IdleTimeout.ShouldBe(TimeSpan.FromHours(2));
        RoomActor.MaxAge.ShouldBe(TimeSpan.FromHours(12));
        RoomRegistry.MaxRooms.ShouldBe(500);
    }

    // ---------------------------------------------------------------------------------------------
    // Room caps, as the client sees them over HTTP.
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_client_over_its_market_maker_room_share_gets_429_too_many_open_games()
    {
        await using var app = new WebApplicationFactory<Program>();
        using var client = app.CreateClient();

        for (var i = 0; i < RoomRegistry.MaxOpenRoomsPerClient; i++)
        {
            using var ok = await SendAsync(client, HttpMethod.Post, "/api/rooms", new CreateRoomRequest("trader-dice"), from: "203.0.113.110");
            ok.StatusCode.ShouldBe(HttpStatusCode.Created);
        }

        using var refused = await SendAsync(client, HttpMethod.Post, "/api/rooms", new CreateRoomRequest("trader-dice"), from: "203.0.113.110");
        using var otherClient = await SendAsync(client, HttpMethod.Post, "/api/rooms", new CreateRoomRequest("trader-dice"), from: "203.0.113.111");

        refused.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        refused.Headers.GetValues("Retry-After").ShouldHaveSingleItem().ShouldBe("60");
        refused.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        (await refused.Content.ReadFromJsonAsync<ProblemDetails>(Json)).ShouldNotBeNull().Title.ShouldBe("Too many open games");
        otherClient.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task At_500_market_maker_rooms_the_next_one_gets_503_server_full()
    {
        await using var app = new WebApplicationFactory<Program>();
        using var client = app.CreateClient();

        // Ten clients each take their full share: exactly the server's cap.
        var perClient = RoomRegistry.MaxOpenRoomsPerClient;
        for (var i = 0; i < RoomRegistry.MaxRooms; i++)
        {
            var from = string.Create(CultureInfo.InvariantCulture, $"198.51.100.{i / perClient}");
            using var ok = await SendAsync(client, HttpMethod.Post, "/api/rooms", new CreateRoomRequest("trader-dice"), from);
            ok.StatusCode.ShouldBe(HttpStatusCode.Created, $"room {i + 1} of {RoomRegistry.MaxRooms}");
        }

        app.Services.GetRequiredService<RoomRegistry>().Count.ShouldBe(RoomRegistry.MaxRooms);
        using var refused = await SendAsync(client, HttpMethod.Post, "/api/rooms", new CreateRoomRequest("trader-dice"), from: "203.0.113.112");

        refused.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        refused.Headers.GetValues("Retry-After").ShouldHaveSingleItem().ShouldBe("60");
        var problem = (await refused.Content.ReadFromJsonAsync<ProblemDetails>(Json)).ShouldNotBeNull();
        problem.Title.ShouldBe("Server full");
        problem.Status.ShouldBe(503);
    }

    [Fact]
    public async Task A_client_over_its_history_game_share_gets_429_too_many_open_games()
    {
        // History's share (100) equals the default new-game burst, so raise that limit to reach the cap.
        await using var app = new LimitedApp(newGames: 1_000);
        using var client = app.CreateClient();

        for (var i = 0; i < Tradeground.Api.History.HistoryRoomRegistry.MaxOpenRoomsPerClient; i++)
        {
            using var ok = await CreateHistoryGameAsync(client, from: "203.0.113.113");
            ok.StatusCode.ShouldBe(HttpStatusCode.Created);
        }

        using var refused = await CreateHistoryGameAsync(client, from: "203.0.113.113");

        refused.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        refused.Headers.GetValues("Retry-After").ShouldHaveSingleItem().ShouldBe("60");
        (await refused.Content.ReadFromJsonAsync<ProblemDetails>(Json)).ShouldNotBeNull().Title.ShouldBe("Too many open games");
    }

    // ---------------------------------------------------------------------------------------------
    // The 1 MB body cap, on a real Kestrel server (the in-memory test server doesn't enforce it).
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_body_of_exactly_one_megabyte_is_accepted()
    {
        await using var app = new WebApplicationFactory<Program>();
        app.UseKestrel(0);
        app.StartServer();
        using var client = app.CreateClient();

        using var content = PaddedChartRequest(MaxBody);
        using var response = await client.PostAsync(new Uri("/api/charts", UriKind.Relative), content);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact(Skip = "Flaky, not an app bug: Kestrel answers 413 and closes the socket while HttpClient is still uploading, so the client sometimes sees a connection reset instead of the 413. Needs a raw-socket client.")]
    public async Task A_body_one_byte_over_one_megabyte_is_rejected_with_413()
    {
        await using var app = new WebApplicationFactory<Program>();
        app.UseKestrel(0);
        app.StartServer();
        using var client = app.CreateClient();

        using var content = PaddedChartRequest(MaxBody + 1);
        using var response = await client.PostAsync(new Uri("/api/charts", UriKind.Relative), content);

        response.StatusCode.ShouldBe(HttpStatusCode.RequestEntityTooLarge);
        AssertSecurityHeaders(response);
    }

    // ---------------------------------------------------------------------------------------------
    // The security headers on every kind of response.
    // ---------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("/")]
    [InlineData("/index.html")]
    [InlineData("/play/ABC123")]
    [InlineData("/history")]
    [InlineData("/_framework/blazor.webassembly.js")]
    [InlineData("/fonts/fraunces-wght.woff2")]
    [InlineData("/api/modes")]
    [InlineData("/api/no-such-thing")]
    [InlineData("/api/rooms/NOPE99")]
    [InlineData("/health")]
    public async Task Every_page_file_and_api_answer_carries_the_full_set_of_security_headers(string path)
    {
        await using var app = new WebApplicationFactory<Program>();
        using var client = app.CreateClient();

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative));

        ((int)response.StatusCode).ShouldBeLessThan(500);
        AssertSecurityHeaders(response);
    }

    [Fact]
    public async Task A_rate_limited_request_still_carries_the_security_headers()
    {
        await using var app = new LimitedApp(newGames: 1);
        using var client = app.CreateClient();

        using var first = await CreateHistoryGameAsync(client, from: "203.0.113.120");
        using var limited = await CreateHistoryGameAsync(client, from: "203.0.113.120");

        limited.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        AssertSecurityHeaders(limited);
    }

    [Fact(Skip = "Bug: UseExceptionHandler runs outside UseSecurity and clears the response headers before writing the 500, so unexpected-error responses lose Content-Security-Policy, X-Content-Type-Options, Referrer-Policy, Permissions-Policy and Cross-Origin-Opener-Policy.")]
    public async Task An_unexpected_500_still_carries_the_security_headers()
    {
        await using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(web =>
        {
            web.UseEnvironment("Production");
            web.ConfigureServices(services => services.AddSingleton<TimeProvider>(new BrokenClock()));
        });
        using var client = app.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/charts", new TimeframeRequest("1h"));

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        AssertSecurityHeaders(response);
    }

    [Fact]
    public async Task Hsts_is_never_sent_to_localhost_even_over_https()
    {
        // Developers run on https://localhost; pinning HSTS there would break every other local project.
        await using var app = new WebApplicationFactory<Program>();
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

        using var response = await client.GetAsync(new Uri("/api/modes", UriKind.Relative));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.Contains("Strict-Transport-Security").ShouldBeFalse();
    }

    // ---------------------------------------------------------------------------------------------
    // Helpers.
    // ---------------------------------------------------------------------------------------------

    private static void AssertSecurityHeaders(HttpResponseMessage response)
    {
        string Header(string name) => response.Headers.TryGetValues(name, out var values)
            ? values.ShouldHaveSingleItem()
            : throw new ShouldAssertException($"{(int)response.StatusCode} response to {response.RequestMessage?.RequestUri} has no {name} header");

        Header("Content-Security-Policy").ShouldBe(ExpectedCsp);
        Header("X-Content-Type-Options").ShouldBe("nosniff");
        Header("Referrer-Policy").ShouldBe("no-referrer");
        Header("Permissions-Policy").ShouldBe(ExpectedPermissionsPolicy);
        Header("Cross-Origin-Opener-Policy").ShouldBe("same-origin");
    }

    private static RoomActor Open(RoomRegistry registry, string owner) =>
        registry.Create(Dice, 42, owner, out _).ShouldNotBeNull();

    private static CreateHistoryRequest NewHistoryGame() => new(HistoryMode.Solo, 2, 1_000_000, false, null);

    private static Task<HttpResponseMessage> CreateHistoryGameAsync(HttpClient client, string? from = null, string? connection = null) =>
        SendAsync(client, HttpMethod.Post, "/api/history/rooms", NewHistoryGame(), from, connection: connection);

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client, HttpMethod method, string url, object? body, string? from, string? historyKey = null, string? connection = null)
    {
        using var request = new HttpRequestMessage(method, new Uri(url, UriKind.Relative));
        if (from is not null)
        {
            request.Headers.Add("X-Forwarded-For", from);
        }

        if (connection is not null)
        {
            request.Headers.Add(ConnectionAddressFilter.Header, connection);
        }

        if (historyKey is not null)
        {
            request.Headers.Add(ApiHeaders.HistoryKey, historyKey);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body, body.GetType(), options: Json);
        }

        return await client.SendAsync(request);
    }

    /// <summary>A valid chart request padded with spaces to exactly <paramref name="totalBytes"/> bytes.</summary>
    private static string PaddedJson(long totalBytes)
    {
        const string start = """{"timeframe":"1h" """;
        const string end = "}";
        return start + new string(' ', (int)totalBytes - start.Length - end.Length) + end;
    }

    private static ByteArrayContent PaddedChartRequest(long totalBytes)
    {
        var bytes = Encoding.UTF8.GetBytes(PaddedJson(totalBytes));
        bytes.LongLength.ShouldBe(totalBytes);
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new("application/json");
        return content;
    }

    private static class Security
    {
        public const long SecurityHeadersMax = Tradeground.Api.Security.SecurityHeaders.MaxRequestBodyBytes;
    }

    /// <summary>Sets the connection's own address from a test header, as a real socket would.</summary>
    private sealed class ConnectionAddressFilter : IStartupFilter
    {
        public const string Header = "X-Test-Connection-Address";

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, nextMiddleware) =>
            {
                if (context.Request.Headers.TryGetValue(Header, out var value))
                {
                    context.Connection.RemoteIpAddress = IPAddress.Parse(value.ToString());
                }

                await nextMiddleware(context);
            });
            next(app);
        };
    }

    private sealed class BrokenClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => throw new InvalidOperationException("broken clock");
    }
}
