using System.Text.RegularExpressions;
using DriveTrack.Integration.Tests.Support;

namespace DriveTrack.Integration.Tests.Components;

internal static class SharedMarkup
{
    private static readonly Regex LatinWord = new(
        @"[A-Za-z]{3,}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly Regex Tag = new(
        @"<[^>]*>",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    public static string ComponentsDirectory { get; } = Path.Combine(
        RepositoryLayout.ProjectDirectory("DriveTrack.Web"), "Components");

    public static string SharedDirectory { get; } = Path.Combine(ComponentsDirectory, "Shared");

    public static string DesignSystemDirectory { get; } = Path.Combine(SharedDirectory, "DesignSystem");

    public static string ReadShared(string fileName) => File.ReadAllText(Find(SharedDirectory, fileName));

    // Tries the segments as a path, then falls back to finding the last segment by name.
    public static string ReadComponent(params string[] segments)
    {
        var path = Path.Combine([ComponentsDirectory, .. segments]);

        return File.ReadAllText(File.Exists(path) ? path : Find(ComponentsDirectory, segments[^1]));
    }

    public static string Find(string root, string fileName)
    {
        var matches = Directory.GetFiles(root, fileName, SearchOption.AllDirectories);

        return matches.Length == 1
            ? matches[0]
            : throw new FileNotFoundException(
                $"Expected exactly one {fileName} under {root}, found {matches.Length}.", fileName);
    }

    public static string[] SharedComponents() =>
    [
        .. Directory
            .GetFiles(SharedDirectory, "*", SearchOption.AllDirectories)
            // Suffix filter, not the glob: on Windows `*.razor` can also match scoped stylesheets.
            .Where(path => path.EndsWith(".razor", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal),
    ];

    public static int Occurrences(string haystack, string needle)
    {
        var count = 0;

        for (var index = haystack.IndexOf(needle, StringComparison.Ordinal);
             index >= 0;
             index = haystack.IndexOf(needle, index + needle.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    public static string TextOf(string html) => Tag.Replace(html, " ").Trim();

    public static bool IsUkrainian(string text) => text.Any(character => character is >= 'Ѐ' and <= 'ӿ');

    public static bool HasLatinWord(string text) => LatinWord.IsMatch(text);

    public static string ElementWithClass(string html, string tag, string className)
    {
        var match = Regex.Match(
            html,
            $"<{tag}[^>]*\\b{Regex.Escape(className)}\\b[^>]*>(?<body>.*?)</{tag}>",
            RegexOptions.Singleline | RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(5));

        Assert.True(match.Success, $"No <{tag}> carrying '{className}' in:{Environment.NewLine}{html}");

        return match.Groups["body"].Value;
    }
}
