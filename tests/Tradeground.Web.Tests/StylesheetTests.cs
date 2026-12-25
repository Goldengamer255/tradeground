using System.Text.RegularExpressions;
using Tradeground.Web.Tests.Support;

namespace Tradeground.Web.Tests;

/// <summary>
/// The page stylesheets stay out of each other's way. Every stylesheet is loaded on every page, so a class
/// name styled in two of them gets both sets of rules wherever it is used.
/// </summary>
/// <remarks>
/// This happened twice. The home page's account teaser and the dashboard's header were both "house", so
/// on wide screens the dashboard took the teaser's two-column grid and its streak was drawn over the
/// player's name. Up or Down's small lanterns and the dashboard's streak lantern were both "lantern", so
/// the dashboard's was shrunk to an 18px box. app.css holds the shared parts (buttons, charts, prose) that
/// the page sheets may build on, so only the page sheets are compared with each other.
/// </remarks>
public sealed partial class StylesheetTests
{
    private static readonly string[] PageSheets = ["site.css", "account.css", "games.css"];

    [Fact]
    public void No_class_is_styled_in_two_page_stylesheets()
    {
        var owners = new Dictionary<string, string>(StringComparer.Ordinal);
        var clashes = new List<string>();
        foreach (var sheet in PageSheets)
        {
            foreach (var name in ClassesStyledIn(WebSource.Read("src", "Tradeground.Web", "wwwroot", "css", sheet)))
            {
                if (owners.TryGetValue(name, out var first))
                {
                    clashes.Add($".{name} is styled in both {first} and {sheet}");
                }
                else
                {
                    owners[name] = sheet;
                }
            }
        }

        owners.ShouldNotBeEmpty();
        clashes.ShouldBeEmpty();
    }

    [Fact]
    public void The_check_would_catch_a_shared_class()
    {
        var first = ClassesStyledIn(".house { display: grid; }\n@media (max-width: 9px) { .house-art { width: 0; } }");
        var second = ClassesStyledIn("/* .house in a comment doesn't count */\n.house,\n.other:hover { color: red; }");

        first.ShouldBe(["house", "house-art"], ignoreOrder: true);
        second.ShouldBe(["house", "other"], ignoreOrder: true);
    }

    /// <summary>
    /// The classes a stylesheet styles directly: those a rule's selector starts with (".house", ".house
    /// .door", ".house:hover"). A class only used further into a selector (".page .house") is the other
    /// sheet's business, so it isn't counted.
    /// </summary>
    private static HashSet<string> ClassesStyledIn(string css)
    {
        var withoutComments = Comment().Replace(css, "");
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match rule in SelectorList().Matches(withoutComments))
        {
            var selectors = rule.Groups[1].Value;
            if (selectors.TrimStart().StartsWith('@'))
            {
                continue;
            }

            foreach (var selector in selectors.Split(','))
            {
                if (LeadingClass().Match(selector) is { Success: true } leading)
                {
                    names.Add(leading.Groups[1].Value);
                }
            }
        }

        return names;
    }

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex Comment();

    // The text before each "{": a selector list, or an at-rule such as @media.
    [GeneratedRegex(@"([^{}]+)\{")]
    private static partial Regex SelectorList();

    [GeneratedRegex(@"^\s*\.([A-Za-z][\w-]*)")]
    private static partial Regex LeadingClass();
}
