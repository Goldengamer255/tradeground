using System.Text.RegularExpressions;
using Tradeground.Web.Tests.Support;

namespace Tradeground.Web.Tests;

/// <summary>
/// Every link written in the app's markup goes somewhere real: a route that exists and, for links to
/// a section (about#data), a section with that id on that page. A typo would otherwise only show up as
/// the lost-in-town page.
/// </summary>
public sealed partial class SiteLinkTests
{
    /// <summary>Every href="..." written as plain text in a .razor file (built ones, with @, are skipped).</summary>
    public static TheoryData<string, string> InternalLinks()
    {
        var links = new TheoryData<string, string>();
        foreach (var (name, text) in WebSource.RazorFiles)
        {
            foreach (var href in Href().Matches(WebSource.WithoutComments(text)).Select(m => m.Groups[1].Value).Distinct())
            {
                if (!href.Contains('@', StringComparison.Ordinal) && !IsExternal(href) && !href.StartsWith('#'))
                {
                    links.Add(name, href);
                }
            }
        }

        return links;
    }

    [Theory]
    [MemberData(nameof(InternalLinks))]
    public void Every_link_goes_to_a_page_that_exists(string file, string href)
    {
        WebSource.IsRoutable(href).ShouldBeTrue($"{file} links to \"{href}\", but no page has that route");
    }

    [Theory]
    [MemberData(nameof(InternalLinks))]
    public void Every_link_to_a_section_finds_that_section(string file, string href)
    {
        if (WebSource.Fragment(href) is not { } fragment)
        {
            return;
        }

        var path = "/" + WebSource.StripQueryAndFragment(href).Trim('/');
        var page = WebSource.PageFor(path);
        var source = WebSource.RazorFiles.Single(f => f.Name.EndsWith($"/{page.Name}.razor", StringComparison.Ordinal)).Text;
        WebSource.StaticIds(source).ShouldContain(fragment, $"{file} links to \"{href}\", but {page.Name}.razor has no id=\"{fragment}\"");
    }

    [Fact]
    public void Links_within_a_page_find_their_section_on_that_page()
    {
        var checkedAny = false;
        foreach (var (name, text) in WebSource.RazorFiles)
        {
            foreach (var href in Href().Matches(WebSource.WithoutComments(text)).Select(m => m.Groups[1].Value).Where(h => h.StartsWith('#')))
            {
                checkedAny = true;
                WebSource.StaticIds(text).ShouldContain(href[1..], $"{name} links to \"{href}\" but has no such id");
            }
        }

        checkedAny.ShouldBeTrue("the skip link and the home page's #levels should be found");
    }

    [Fact]
    public void Every_address_the_code_navigates_to_is_a_page()
    {
        // Nav.NavigateTo("me") and Nav.NavigateTo($"history/{seat.Code}"): fill each {hole} with a
        // sample value and check the result is a route.
        var targets = WebSource.RazorFiles
            .SelectMany(file => NavigateTo().Matches(file.Text).Select(m => (file.Name, Target: Hole().Replace(m.Groups[1].Value, "ABC123"))))
            .ToList();

        targets.ShouldNotBeEmpty();
        foreach (var (name, target) in targets)
        {
            WebSource.IsRoutable(target).ShouldBeTrue($"{name} navigates to \"{target}\", which no page handles");
        }
    }

    [Fact]
    public void External_links_say_rel_noopener()
    {
        foreach (var (name, text) in WebSource.RazorFiles)
        {
            foreach (Match anchor in Anchor().Matches(WebSource.WithoutComments(text)))
            {
                if (Href().Match(anchor.Value) is { Success: true } href && IsExternal(href.Groups[1].Value))
                {
                    anchor.Value.ShouldContain("rel=\"noopener\"", customMessage: $"{name}: {anchor.Value}");
                }
            }
        }
    }

    [Theory]
    [InlineData("/market-maker")]
    [InlineData("/about")]
    [InlineData("/contact")]
    [InlineData("/terms")]
    [InlineData("/privacy")]
    [InlineData("/disclaimer")]
    public void The_new_pages_have_their_routes(string route)
    {
        WebSource.RouteTemplates.ShouldContain(route);
    }

    [Fact]
    public void No_two_pages_claim_the_same_route()
    {
        var duplicates = WebSource.RouteTemplates
            .GroupBy(template => template.ToLowerInvariant())
            .Where(group => group.Count() > 1)
            .Select(group => group.Key);

        duplicates.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("about#data", true)]
    [InlineData("account?create=true", true)]
    [InlineData("history/ABC123", true)]
    [InlineData("history/ABC123/extra", false)]
    [InlineData("abuot", false)]
    [InlineData("play", false)]
    public void The_route_matcher_itself_works(string href, bool expected)
    {
        WebSource.IsRoutable(href).ShouldBe(expected);
    }

    private static bool IsExternal(string href) =>
        href.StartsWith("http:", StringComparison.OrdinalIgnoreCase) ||
        href.StartsWith("https:", StringComparison.OrdinalIgnoreCase) ||
        href.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"\bhref=""([^""]*)""")]
    private static partial Regex Href();

    [GeneratedRegex(@"<a\b[^>]*>", RegexOptions.Singleline)]
    private static partial Regex Anchor();

    [GeneratedRegex(@"NavigateTo\(\$?""([^""]*)""")]
    private static partial Regex NavigateTo();

    [GeneratedRegex(@"\{[^}]*\}")]
    private static partial Regex Hole();
}
