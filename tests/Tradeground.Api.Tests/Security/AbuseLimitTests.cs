using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Tradeground.Api.Hubs;
using Tradeground.Contracts;
using Tradeground.Engine;

namespace Tradeground.Api.Tests.Security;

/// <summary>
/// The real app with some limits set tiny (any key under "RateLimits"), so a test reaches them in a few steps.
/// </summary>
public sealed class TinyLimitsApp(params (string Key, int Value)[] limits) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        foreach (var (key, value) in limits)
        {
            builder.UseSetting($"RateLimits:{key}", value.ToString(CultureInfo.InvariantCulture));
        }
    }
}

/// <summary>
/// The limits that stop a few scripts from spoiling the site for everyone: guessing room codes, holding
/// open live connections, and flooding the live hub with calls.
/// </summary>
public sealed class AbuseLimitTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    // ---------------------------------------------------------------------------------------------
    // Guessing room codes over HTTP.
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task After_too_many_wrong_room_codes_an_address_is_told_to_slow_down_even_for_a_real_code()
    {
        await using var app = new TinyLimitsApp(("MissedCodesBurst", 3), ("MissedCodesPerMinute", 1));
        using var client = app.CreateClient();
        var code = await CreateRoomAsync(client, from: "203.0.113.200");

        for (var i = 0; i < 3; i++)
        {
            using var miss = await SendAsync(client, HttpMethod.Get, $"/api/rooms/ZZZZZ{i}", from: "203.0.113.201");
            miss.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }

        using var blocked = await SendAsync(client, HttpMethod.Get, $"/api/rooms/{code}", from: "203.0.113.201");
        using var someoneElse = await SendAsync(client, HttpMethod.Get, $"/api/rooms/{code}", from: "203.0.113.202");

        blocked.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        blocked.Headers.GetValues("Retry-After").ShouldHaveSingleItem().ShouldBe("60");
        (await blocked.Content.ReadFromJsonAsync<ProblemDetails>(Json)).ShouldNotBeNull().Title.ShouldBe("Too many wrong room codes");
        someoneElse.StatusCode.ShouldBe(HttpStatusCode.OK, "only the guessing address is slowed down");
    }

    [Fact]
    public async Task Looking_up_a_room_you_have_the_code_for_never_uses_up_the_allowance()
    {
        await using var app = new TinyLimitsApp(("MissedCodesBurst", 2), ("MissedCodesPerMinute", 1));
        using var client = app.CreateClient();
        var code = await CreateRoomAsync(client, from: "203.0.113.203");

        for (var i = 0; i < 20; i++)
        {
            using var found = await SendAsync(client, HttpMethod.Get, $"/api/rooms/{code}", from: "203.0.113.203");
            found.StatusCode.ShouldBe(HttpStatusCode.OK, $"lookup {i + 1}");
        }
    }

    [Fact]
    public async Task Wrong_codes_for_history_rooms_count_too()
    {
        await using var app = new TinyLimitsApp(("MissedCodesBurst", 2), ("MissedCodesPerMinute", 1));
        using var client = app.CreateClient();

        using var first = await SendAsync(client, HttpMethod.Get, "/api/history/rooms/ZZZZZ1", from: "203.0.113.204");
        using var second = await SendAsync(client, HttpMethod.Get, "/api/history/rooms/ZZZZZ2", from: "203.0.113.204");
        using var third = await SendAsync(client, HttpMethod.Get, "/api/history/rooms/ZZZZZ3", from: "203.0.113.204");

        first.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        second.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        third.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task A_class_mistyping_the_code_a_few_times_is_never_slowed_down_with_the_default_limits()
    {
        await using var app = new WebApplicationFactory<Program>();
        using var client = app.CreateClient();
        var code = await CreateRoomAsync(client, from: "203.0.113.205");

        // Ten students get it wrong once each (a 0 is never in a real code), then everyone gets in.
        for (var i = 0; i < 10; i++)
        {
            using var typo = await SendAsync(client, HttpMethod.Get, $"/api/rooms/{code[..4]}0{i}", from: "203.0.113.206");
            typo.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }

        for (var i = 0; i < 30; i++)
        {
            using var seat = await SendAsync(client, HttpMethod.Post, $"/api/rooms/{code}/players", from: "203.0.113.206");
            seat.StatusCode.ShouldBe(HttpStatusCode.OK, $"student {i + 1}");
        }
    }

    // ---------------------------------------------------------------------------------------------
    // The live hub.
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task One_address_can_only_hold_its_share_of_live_connections()
    {
        await using var app = new TinyLimitsApp(("HubConnectionsPerClient", 2));
        await using var first = Connect(app, from: "203.0.113.210");
        await using var second = Connect(app, from: "203.0.113.210");
        await using var third = Connect(app, from: "203.0.113.210");
        await using var otherSchool = Connect(app, from: "203.0.113.211");

        await first.StartAsync();
        await second.StartAsync();
        await StartAndExpectRefusalAsync(third);
        await otherSchool.StartAsync();

        // Closing a tab gives its place back.
        await first.StopAsync();
        await WaitUntilAsync(() => app.Services.GetRequiredService<HubLimits>().OpenConnections == 2);
        await using var fourth = Connect(app, from: "203.0.113.210");
        await fourth.StartAsync();
        fourth.State.ShouldBe(HubConnectionState.Connected);
    }

    [Fact]
    public async Task The_server_holds_at_most_its_total_of_live_connections()
    {
        await using var app = new TinyLimitsApp(("HubConnectionsTotal", 2));
        await using var first = Connect(app, from: "203.0.113.212");
        await using var second = Connect(app, from: "203.0.113.213");
        await using var third = Connect(app, from: "203.0.113.214");

        await first.StartAsync();
        await second.StartAsync();
        await StartAndExpectRefusalAsync(third);
    }

    [Fact]
    public async Task Calling_the_hub_in_a_tight_loop_is_slowed_down()
    {
        await using var app = new TinyLimitsApp(("HubCallsBurst", 3), ("HubCallsPerSecond", 1));
        using var client = app.CreateClient();
        var code = await CreateRoomAsync(client, from: "203.0.113.215");
        await using var connection = Connect(app, from: "203.0.113.215");
        await connection.StartAsync();

        for (var i = 0; i < 3; i++)
        {
            await connection.InvokeAsync<BookSnapshot>(MarketEvents.Subscribe, code);
        }

        var refused = await Should.ThrowAsync<HubException>(() => connection.InvokeAsync<BookSnapshot>(MarketEvents.Subscribe, code));
        refused.Message.ShouldContain("Too many requests");
    }

    [Fact]
    public async Task The_hub_is_no_back_door_for_guessing_room_codes()
    {
        await using var app = new TinyLimitsApp(("MissedCodesBurst", 2), ("MissedCodesPerMinute", 1));
        using var client = app.CreateClient();
        var code = await CreateRoomAsync(client, from: "203.0.113.216");
        await using var connection = Connect(app, from: "203.0.113.217");
        await connection.StartAsync();

        (await Should.ThrowAsync<HubException>(() => connection.InvokeAsync<BookSnapshot>(MarketEvents.Subscribe, "ZZZZZ1")))
            .Message.ShouldContain("Room not found");
        (await Should.ThrowAsync<HubException>(() => connection.InvokeAsync<HistoryRoomView>(HistoryEvents.Subscribe, "ZZZZZ2")))
            .Message.ShouldContain("Room not found");
        var blocked = await Should.ThrowAsync<HubException>(() => connection.InvokeAsync<BookSnapshot>(MarketEvents.Subscribe, code));

        blocked.Message.ShouldContain("didn't match a room");

        // The guesses are counted per address, shared with HTTP: the same address is slowed down there too.
        using var http = await SendAsync(client, HttpMethod.Get, $"/api/rooms/{code}", from: "203.0.113.217");
        http.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task Opening_live_connections_counts_against_the_api_ceiling()
    {
        await using var app = new TinyLimitsApp(("ApiRequestsBurst", 2), ("ApiRequestsPerSecond", 1));
        using var client = app.CreateClient();
        for (var i = 0; i < 2; i++)
        {
            using var modes = await SendAsync(client, HttpMethod.Get, "/api/modes", from: "203.0.113.218");
            modes.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        await using var connection = Connect(app, from: "203.0.113.218");

        var refused = await Should.ThrowAsync<HttpRequestException>(() => connection.StartAsync());
        refused.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
    }

    // ---------------------------------------------------------------------------------------------
    // Helpers.
    // ---------------------------------------------------------------------------------------------

    /// <summary>A hub connection that arrives through the proxy from <paramref name="from"/>.</summary>
    private static HubConnection Connect(WebApplicationFactory<Program> app, string from) =>
        new HubConnectionBuilder()
            .WithUrl(new Uri(app.Server.BaseAddress, MarketEvents.HubPath.TrimStart('/')), options =>
            {
                options.HttpMessageHandlerFactory = _ => app.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
                options.Headers["X-Forwarded-For"] = from;
            })
            .AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()))
            .Build();

    /// <summary>
    /// A refused connection is closed by the server straight after the handshake, so StartAsync either
    /// throws or returns and the connection drops a moment later. Either way it must not stay connected.
    /// </summary>
    private static async Task StartAndExpectRefusalAsync(HubConnection connection)
    {
        var closed = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.Closed += error =>
        {
            closed.TrySetResult(error);
            return Task.CompletedTask;
        };

        try
        {
            await connection.StartAsync();
        }
        catch (Exception e) when (e is HubException or InvalidOperationException or HttpRequestException)
        {
            connection.State.ShouldBe(HubConnectionState.Disconnected);
            return;
        }

        var error = await closed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        error.ShouldNotBeNull().Message.ShouldContain("Too many live connections");
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++)
        {
            await Task.Delay(50);
        }

        condition().ShouldBeTrue();
    }

    private static async Task<string> CreateRoomAsync(HttpClient client, string from)
    {
        using var created = await SendAsync(client, HttpMethod.Post, "/api/rooms", from, new CreateRoomRequest("trader-dice"));
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await created.Content.ReadFromJsonAsync<CreateRoomResponse>(Json)).ShouldNotBeNull().Code;
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string url, string from, object? body = null)
    {
        using var request = new HttpRequestMessage(method, new Uri(url, UriKind.Relative));
        request.Headers.Add("X-Forwarded-For", from);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, body.GetType(), options: Json);
        }

        return await client.SendAsync(request);
    }
}
