using System.Text.RegularExpressions;
using DriveTrack.Integration.Tests.Support;

namespace DriveTrack.Integration.Tests.Localization;

public class UserFacingTextTests
{
    private static readonly string[] AllowedWords = ["DriveTrack"];

    // Whitespace before the bracket matters: `@if (X)` would otherwise leave X behind as a false offender.
    private static readonly Regex RazorExpression = new(
        @"@[A-Za-z_][A-Za-z0-9_.]*(\s*\[[^\]]*\]|\s*\([^)]*\))?",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly Regex TextNode = new(
        @">([^<]*)<",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly Regex LatinWord = new(
        @"[A-Za-z]{3,}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly string[] UserFacingAttributes =
    [
        "title",
        "alt",
        "placeholder",
        "label",
        "aria-label",
        "aria-description",
        "aria-roledescription",
        "aria-valuetext",
        "aria-placeholder",
    ];

    // Only true directives are dropped; other @ lines are markup.
    private static readonly string[] Directives =
    [
        "@page",
        "@using",
        "@inject",
        "@inherits",
        "@implements",
        "@attribute",
        "@layout",
        "@namespace",
        "@typeparam",
        "@rendermode",
        "@preservewhitespace",
        "@model",
        "@addTagHelper",
        "@removeTagHelper",
        "@tagHelperPrefix",
        "@code",
        "@functions",
    ];

    private static readonly Regex Tag = new(
        @"<[^>]*>",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly Regex Attribute = new(
        @"(?<name>[A-Za-z-]+)\s*=\s*""(?<value>[^""]*)""",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    [Fact]
    public void There_are_razor_components_to_scan()
    {
        // Guards the scan below: an empty file set makes it vacuously true.
        Assert.NotEmpty(ComponentFiles());
    }

    [Fact]
    public void No_component_renders_a_literal_Latin_word()
    {
        var offenders = new List<string>();

        foreach (var path in ComponentFiles())
        {
            var markup = StripNonMarkup(File.ReadAllText(path));

            foreach (Match node in TextNode.Matches(markup))
            {
                var text = Strip(node.Groups[1].Value);

                if (LatinWord.IsMatch(text))
                {
                    offenders.Add($"{Path.GetFileName(path)}: {text.Trim()}");
                }
            }
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void No_component_renders_a_literal_Latin_word_in_a_user_facing_attribute()
    {
        var offenders = new List<string>();

        foreach (var path in ComponentFiles())
        {
            var markup = StripNonMarkup(File.ReadAllText(path));

            foreach (Match tag in Tag.Matches(markup))
            {
                foreach (Match attribute in Attribute.Matches(tag.Value))
                {
                    var name = attribute.Groups["name"].Value;

                    if (!UserFacingAttributes.Contains(name, StringComparer.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var value = Strip(attribute.Groups["value"].Value);

                    if (LatinWord.IsMatch(value))
                    {
                        offenders.Add($"{Path.GetFileName(path)}: {name} = {value.Trim()}");
                    }
                }
            }
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void The_error_page_no_longer_carries_the_development_mode_block()
    {
        var errorPage = File.ReadAllText(Path.Combine(
            RepositoryLayout.ProjectDirectory("DriveTrack.Web"),
            "Components", "Pages", "Errors", "ErrorPage.razor"));

        Assert.DoesNotContain("Development Mode", errorPage, StringComparison.Ordinal);
        Assert.DoesNotContain("ASPNETCORE_ENVIRONMENT", errorPage, StringComparison.Ordinal);
    }

    private static string[] ComponentFiles() =>
        Directory.GetFiles(
            Path.Combine(RepositoryLayout.ProjectDirectory("DriveTrack.Web"), "Components"),
            "*.razor",
            SearchOption.AllDirectories);

    private static string StripNonMarkup(string source)
    {
        source = Regex.Replace(source, @"@\*.*?\*@", " ", RegexOptions.Singleline, TimeSpan.FromSeconds(5));
        source = Regex.Replace(source, @"<!--.*?-->", " ", RegexOptions.Singleline, TimeSpan.FromSeconds(5));
        source = RemoveBraceBlocks(source, "@code");
        source = RemoveBraceBlocks(source, "@{");

        var lines = source.Split('\n').Where(line => !IsDirectiveLine(line));

        return string.Join('\n', lines);
    }

    // The name must end at the directive: `@usingTheThing` is an expression.
    private static bool IsDirectiveLine(string line)
    {
        var trimmed = line.TrimStart();

        return Array.Exists(
            Directives,
            directive => trimmed.StartsWith(directive, StringComparison.Ordinal)
                && (trimmed.Length == directive.Length
                    || !char.IsLetterOrDigit(trimmed[directive.Length])));
    }

    private static string RemoveBraceBlocks(string source, string opener)
    {
        var start = source.IndexOf(opener, StringComparison.Ordinal);

        while (start >= 0)
        {
            var brace = source.IndexOf('{', start);

            if (brace < 0)
            {
                break;
            }

            var depth = 0;
            var end = brace;

            for (; end < source.Length; end++)
            {
                if (source[end] == '{')
                {
                    depth++;
                }
                else if (source[end] == '}' && --depth == 0)
                {
                    break;
                }
            }

            if (end >= source.Length)
            {
                break;
            }

            source = source.Remove(start, end - start + 1);
            start = source.IndexOf(opener, StringComparison.Ordinal);
        }

        return source;
    }

    private static string Strip(string text)
    {
        text = RazorExpression.Replace(text, " ");
        text = Regex.Replace(text, @"[{}]", " ", RegexOptions.None, TimeSpan.FromSeconds(5));

        return AllowedWords.Aggregate(
            text,
            (current, word) => current.Replace(word, " ", StringComparison.Ordinal));
    }
}
