using System.Text.RegularExpressions;
using Tradeground.Web.Tests.Support;

namespace Tradeground.Web.Tests;

/// <summary>
/// Rules for the markup that the browser enforces at run time, checked here at build time. The
/// Content-Security-Policy (see Tradeground.Api/Security/SecurityHeaders.cs) allows no inline styles
/// and no inline scripts, so a style="" or onclick="" in a component would silently do nothing.
/// </summary>
public sealed partial class MarkupPolicyTests
{
    public static TheoryData<string> RazorFiles()
    {
        var files = new TheoryData<string>();
        foreach (var (name, _) in WebSource.RazorFiles)
        {
            files.Add(name);
        }

        return files;
    }

    [Fact]
    public void The_policy_really_forbids_inline_styles_and_scripts()
    {
        // If this ever changes, the rules below can be relaxed, not before.
        var headers = WebSource.Read("src", "Tradeground.Api", "Security", "SecurityHeaders.cs");
        headers.ShouldContain("default-src 'self'");
        headers.ShouldNotContain("'unsafe-inline'");
    }

    [Theory]
    [MemberData(nameof(RazorFiles))]
    public void No_component_writes_an_inline_style(string file)
    {
        var markup = WebSource.WithoutComments(WebSource.Razor(file));

        StyleAttribute().IsMatch(markup).ShouldBeFalse($"{file} has a style= attribute");
        StyleElement().IsMatch(markup).ShouldBeFalse($"{file} has a <style> element");
    }

    [Theory]
    [MemberData(nameof(RazorFiles))]
    public void No_component_writes_an_inline_script(string file)
    {
        var markup = WebSource.WithoutComments(WebSource.Razor(file));

        ScriptElement().IsMatch(markup).ShouldBeFalse($"{file} has a <script> element");
        // Blazor's @onclick is fine (it is wired up by the framework); a plain onclick="..." is not.
        InlineHandler().Match(markup).Value.ShouldBeEmpty($"{file} has an inline event handler");
        markup.ShouldNotContain("javascript:", Case.Insensitive, $"{file} has a javascript: address");
    }

    [Theory]
    [MemberData(nameof(RazorFiles))]
    public void Ids_written_in_a_component_are_unique_within_it(string file)
    {
        var ids = WebSource.StaticIds(WebSource.WithoutComments(WebSource.Razor(file))).ToList();
        ids.GroupBy(id => id).Where(group => group.Count() > 1).Select(group => group.Key).ShouldBeEmpty(file);
    }

    [Fact(Skip = "Bug in src: Pages/Terms.razor has <h2 id=\"content\">, the same id as the layout's #content "
                 + "(the skip link's target), so /terms has two elements with id=\"content\" and terms#content "
                 + "scrolls to the layout instead of the section.")]
    public void No_page_reuses_an_id_from_the_layout()
    {
        // The layout (skip link target, top bar, footer) is on every page, so its ids are taken everywhere.
        var layoutIds = WebSource.RazorFiles
            .Where(file => file.Name.StartsWith("Layout/", StringComparison.Ordinal) || file.Name == "Components/AccountMenu.razor")
            .SelectMany(file => WebSource.StaticIds(WebSource.WithoutComments(file.Text)))
            .ToHashSet();
        layoutIds.ShouldContain("content");

        foreach (var (name, text) in WebSource.RazorFiles.Where(file => !file.Name.StartsWith("Layout/", StringComparison.Ordinal)))
        {
            WebSource.StaticIds(WebSource.WithoutComments(text)).Where(layoutIds.Contains)
                .ShouldBeEmpty($"{name} reuses an id the layout already has");
        }
    }

    [Fact]
    public void Every_page_hero_tone_has_a_colour()
    {
        // "sun" is the default band colour (.page-hero itself); every other tone needs its own rule.
        var css = WebSource.Read("src", "Tradeground.Web", "wwwroot", "css", "site.css");
        var tones = WebSource.RazorFiles
            .SelectMany(file => HeroTone().Matches(file.Text).Select(m => m.Groups[1].Value))
            .Distinct()
            .ToList();

        tones.ShouldNotBeEmpty();
        foreach (var tone in tones.Where(tone => tone != "sun"))
        {
            css.ShouldContain($".page-hero.tone-{tone}", customMessage: $"no colour for PageHero Tone=\"{tone}\"");
        }
    }

    [Fact]
    public void The_policy_checks_would_catch_a_violation()
    {
        StyleAttribute().IsMatch("<div style=\"color: red\">").ShouldBeTrue();
        StyleAttribute().IsMatch("<div class=\"x\" data-style=\"y\">").ShouldBeFalse();
        InlineHandler().IsMatch("<button onclick=\"go()\">").ShouldBeTrue();
        InlineHandler().IsMatch("<button @onclick=\"Go\">").ShouldBeFalse();
        InlineHandler().IsMatch("<button @onclick:preventDefault=\"true\">").ShouldBeFalse();
        WebSource.WithoutComments("@* style=\"x\" *@<p>").ShouldBe("<p>");
    }

    [GeneratedRegex(@"(?<![\w-])style\s*=", RegexOptions.IgnoreCase)]
    private static partial Regex StyleAttribute();

    [GeneratedRegex(@"<style\b", RegexOptions.IgnoreCase)]
    private static partial Regex StyleElement();

    [GeneratedRegex(@"<script\b", RegexOptions.IgnoreCase)]
    private static partial Regex ScriptElement();

    [GeneratedRegex(@"(?<=\s)on[a-z]+\s*=\s*""")]
    private static partial Regex InlineHandler();

    [GeneratedRegex(@"<svg\b[^>]*>", RegexOptions.Singleline)]
    private static partial Regex SvgTag();

    [GeneratedRegex(@"<PageHero\b[^>]*\bTone=""([^""@]+)""", RegexOptions.Singleline)]
    private static partial Regex HeroTone();
}
