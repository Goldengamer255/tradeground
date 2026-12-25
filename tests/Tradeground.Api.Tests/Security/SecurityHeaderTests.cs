using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Tradeground.Api.Security;
using Tradeground.Contracts;

namespace Tradeground.Api.Tests.Security;

/// <summary>The browser security headers, HTTPS-only behind Azure's proxy, and what errors give away.</summary>
public sealed class SecurityHeaderTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Theory]
    [InlineData("/")]
    [InlineData("/api/modes")]
    public async Task Every_response_switches_off_unused_browser_features_and_isolates_the_window(string path)
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative));

        var permissions = response.Headers.GetValues("Permissions-Policy").ShouldHaveSingleItem();
        foreach (var feature in new[] { "camera=()", "microphone=()", "geolocation=()", "payment=()", "usb=()" })
        {
            permissions.ShouldContain(feature);
        }

        response.Headers.GetValues("Cross-Origin-Opener-Policy").ShouldHaveSingleItem().ShouldBe("same-origin");
        response.Headers.GetValues("Content-Security-Policy").ShouldHaveSingleItem().ShouldBe(SecurityHeaders.ContentSecurityPolicy);
        response.Headers.GetValues("X-Content-Type-Options").ShouldHaveSingleItem().ShouldBe("nosniff");
    }

    [Fact]
    public void The_content_security_policy_is_still_only_this_origin()
    {
        // Moving the policy into its own file must not have loosened it.
        SecurityHeaders.ContentSecurityPolicy.ShouldBe(
            "default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; img-src 'self' data:; " +
            "base-uri 'self'; form-action 'self'; frame-ancestors 'none'");
    }

    [Fact]
    public async Task Https_responses_tell_the_browser_to_use_only_https_for_a_year()
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://tradeground.test") });

        using var response = await client.GetAsync(new Uri("/api/modes", UriKind.Relative));

        response.Headers.GetValues("Strict-Transport-Security").ShouldHaveSingleItem().ShouldBe("max-age=31536000");
    }

    [Fact]
    public async Task Plain_http_responses_never_send_hsts()
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("http://tradeground.test") });

        using var response = await client.GetAsync(new Uri("/api/modes", UriKind.Relative));

        response.Headers.Contains("Strict-Transport-Security").ShouldBeFalse("browsers ignore HSTS over plain HTTP anyway");
    }

    [Fact]
    public async Task Behind_azures_proxy_a_request_that_arrived_over_https_gets_hsts()
    {
        // Azure's proxy ends HTTPS and talks plain HTTP to the container, adding X-Forwarded-Proto: https.
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("http://tradeground.test") });
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/api/modes", UriKind.Relative));
        request.Headers.Add("X-Forwarded-Proto", "https");

        using var response = await client.SendAsync(request);

        response.Headers.Contains("Strict-Transport-Security").ShouldBeTrue();
    }

    [Fact]
    public void Request_bodies_are_capped_at_one_megabyte()
    {
        var kestrel = factory.Services.GetRequiredService<IOptions<KestrelServerOptions>>().Value;

        kestrel.Limits.MaxRequestBodySize.ShouldBe(1024 * 1024);
    }

    [Fact]
    public async Task In_production_an_unexpected_error_is_a_plain_500_with_no_stack_trace()
    {
        // A clock that throws makes starting an Up or Down run fail deep inside the app.
        await using var production = factory.WithWebHostBuilder(web =>
        {
            web.UseEnvironment("Production");
            web.ConfigureServices(services => services.AddSingleton<TimeProvider>(new BrokenClock()));
        });
        using var client = production.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/charts", new TimeframeRequest("1h"));
        var body = await response.Content.ReadAsStringAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        body.ShouldNotContain(BrokenClock.Message);
        body.ShouldNotContain("Tradeground.");
        body.ShouldNotContain(" at ");
        var problem = (await response.Content.ReadFromJsonAsync<ProblemDetails>()).ShouldNotBeNull();
        problem.Status.ShouldBe(500);
    }

    private sealed class BrokenClock : TimeProvider
    {
        public const string Message = "secret internal detail";

        public override DateTimeOffset GetUtcNow() => throw new InvalidOperationException(Message);
    }
}
