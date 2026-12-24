using System.Net;
using Tradeground.Web.Services;

namespace Tradeground.Web.Tests;

public sealed class AccountApiTests
{
    [Fact]
    public void Form_errors_are_kept_per_field_so_each_shows_next_to_its_box()
    {
        const string body = """
            {"title":"One or more validation errors occurred.","status":400,
             "errors":{"Password":["Passwords need at least 10 characters."],"DisplayName":["That display name is taken. Try another."]}}
            """;

        var result = AccountApi.ReadProblem<string>(HttpStatusCode.BadRequest, body);

        result.Ok.ShouldBeFalse();
        result.ErrorFor("password").ShouldBe("Passwords need at least 10 characters.", "field names match without regard to case");
        result.ErrorFor("DisplayName").ShouldBe("That display name is taken. Try another.");
        result.ErrorFor("Email").ShouldBeNull();
    }

    [Fact]
    public void A_problem_detail_becomes_the_message()
    {
        const string body = """{"title":"Sign-in failed","status":401,"detail":"That email and password don't match an account."}""";

        var result = AccountApi.ReadProblem<string>(HttpStatusCode.Unauthorized, body);

        result.Error.ShouldBe("That email and password don't match an account.");
        result.FieldErrors.ShouldBeEmpty();
    }

    [Fact]
    public void A_response_without_a_body_still_gets_a_readable_message()
    {
        AccountApi.ReadProblem<string>(HttpStatusCode.TooManyRequests, "").Error.ShouldBe("Too many attempts. Wait a minute and try again.");
    }
}
