using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;

namespace Tradeground.Web.Tests.Support;

/// <summary>
/// The browser app's source files and routes, for tests that check the markup as written: links point
/// at real pages, no inline styles, and so on. Finds the repository by walking up to Tradeground.sln.
/// </summary>
internal static partial class WebSource
{
    private static readonly Lazy<string> RootPath = new(FindRoot);

    public static string Root => RootPath.Value;

    public static string WebProject => Path.Combine(Root, "src", "Tradeground.Web");

    /// <summary>Every .razor file in the browser app, as (path relative to the project, text).</summary>
    public static IReadOnlyList<(string Name, string Text)> RazorFiles { get; } =
        Directory.EnumerateFiles(WebProject, "*.razor", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .OrderBy(path => path, StringComparer.Ordinal)
            .Select(path => (Path.GetRelativePath(WebProject, path).Replace('\\', '/'), File.ReadAllText(path)))
            .ToList();

    public static string Read(params string[] relativeToRoot) => File.ReadAllText(Path.Combine([Root, .. relativeToRoot]));

    /// <summary>The text of one .razor file, by its path inside the web project ("Pages/Terms.razor").</summary>
    public static string Razor(string name) => RazorFiles.Single(file => file.Name == name).Text;

    /// <summary>The markup with Razor comments (@* ... *@) removed, so a comment that says "style=" doesn't count.</summary>
    public static string WithoutComments(string razor) => RazorComment().Replace(razor, "");

    /// <summary>Every route template in the app, from the [Route] attributes the @page directives become.</summary>
    public static IReadOnlyList<string> RouteTemplates { get; } =
        typeof(App).Assembly.GetTypes()
            .Where(type => typeof(IComponent).IsAssignableFrom(type))
            .SelectMany(type => type.GetCustomAttributes<RouteAttribute>())
            .Select(route => route.Template)
            .ToList();

    /// <summary>The page component for a route template ("/about"), so a test can find its source file.</summary>
    public static Type PageFor(string template) =>
        typeof(App).Assembly.GetTypes().Single(type => type.GetCustomAttributes<RouteAttribute>().Any(route => route.Template == template));

    /// <summary>
    /// Whether an app-relative address ("history/ABC123", "", "account?create=true", "about#data") is
    /// matched by one of the app's routes. Query and fragment are ignored; {Parameter} segments match any
    /// one non-empty segment.
    /// </summary>
    public static bool IsRoutable(string href)
    {
        var path = StripQueryAndFragment(href).Trim('/');
        var segments = path.Length == 0 ? [] : path.Split('/');
        return RouteTemplates.Any(template => Matches(template, segments));
    }

    public static string StripQueryAndFragment(string href)
    {
        var end = href.IndexOfAny(['?', '#']);
        return end < 0 ? href : href[..end];
    }

    /// <summary>The fragment of an address ("about#data" gives "data"), or null.</summary>
    public static string? Fragment(string href)
    {
        var hash = href.IndexOf('#', StringComparison.Ordinal);
        return hash < 0 ? null : href[(hash + 1)..];
    }

    /// <summary>Static id="..." attributes in some markup (ids built with @ are skipped).</summary>
    public static IEnumerable<string> StaticIds(string markup) =>
        IdAttribute().Matches(markup).Select(match => match.Groups[1].Value);

    private static bool Matches(string template, string[] segments)
    {
        var trimmed = template.Trim('/');
        var parts = trimmed.Length == 0 ? [] : trimmed.Split('/');
        if (parts.Length != segments.Length)
        {
            return false;
        }

        for (var i = 0; i < parts.Length; i++)
        {
            var isParameter = parts[i].StartsWith('{') && parts[i].EndsWith('}');
            if (isParameter ? segments[i].Length == 0 : !string.Equals(parts[i], segments[i], StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Tradeground.sln")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Couldn't find Tradeground.sln above the test output folder.");
    }

    [GeneratedRegex(@"@\*.*?\*@", RegexOptions.Singleline)]
    private static partial Regex RazorComment();

    [GeneratedRegex(@"\bid=""([^""@]+)""")]
    private static partial Regex IdAttribute();
}
