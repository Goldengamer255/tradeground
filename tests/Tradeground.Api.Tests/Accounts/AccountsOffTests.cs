using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Tradeground.Api.Records;
using Tradeground.Contracts;
using static Tradeground.Api.Tests.Accounts.AccountsApp;

namespace Tradeground.Api.Tests.Accounts;

/// <summary>With no database configured (the default), the app runs for guests exactly as before.</summary>
public sealed class AccountsOffTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Without_a_database_accounts_report_that_they_are_off()
    {
        using var client = factory.CreateClient();

        var status = await client.GetFromJsonAsync<AccountStatus>("/api/account/status", Json);

        status.ShouldBe(new AccountStatus(false, null));
        factory.Services.GetRequiredService<IGameRecords>().ShouldBeOfType<NoGameRecords>();
    }

    [Theory]
    [InlineData("/account")]
    [InlineData("/me")]
    [InlineData("/leaderboard")]
    public async Task The_account_pages_load_the_app_so_they_can_explain_themselves(string path)
    {
        using var client = factory.CreateClient();

        var html = await client.GetStringAsync(new Uri(path, UriKind.Relative));

        html.ShouldContain("_framework/blazor.webassembly.js");
        html.ShouldContain("css/account.css");
    }

    [Theory]
    [InlineData("GET", "/api/account/me")]
    [InlineData("GET", "/api/account/dashboard")]
    [InlineData("POST", "/api/account/login")]
    [InlineData("POST", "/api/account/register")]
    [InlineData("DELETE", "/api/account")]
    [InlineData("GET", "/api/leaderboard/history")]
    public async Task Without_a_database_every_other_account_address_explains_that_accounts_are_off(string method, string path)
    {
        using var client = factory.CreateClient();

        using var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), new Uri(path, UriKind.Relative)));

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var problem = (await response.Content.ReadFromJsonAsync<ProblemDetails>(Json)).ShouldNotBeNull();
        problem.Title.ShouldBe("Accounts are off");
    }
}
