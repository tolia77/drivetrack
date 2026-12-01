using System.Net;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using DriveTrack.Integration.Tests.Persistence;
using DriveTrack.Integration.Tests.Support;

namespace DriveTrack.Integration.Tests.Components;

public class TerminalScreenTests(PostgresFixture postgres)
{
    private static readonly Regex PageHead = new(
        @"<div\b[^>]*class=""(?<classes>[^""]*\bdt-page-head\b[^""]*)""[^>]*>(?<body>.*?)</div>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly Regex Heading = new(
        @"<h1\b[^>]*\bclass=""(?<classes>[^""]*)""",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly Regex Paragraph = new(
        @"<p\b[^>]*>(?<body>.*?)</p>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly Regex Subheading = new(
        @"<h2\b[^>]*>(?<body>.*?)</h2>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    public static TheoryData<string, bool, string> Screens() => new()
    {
        { "/access-denied", true, "AccessDeniedMessage" },
        { "/not-found", true, "NotFoundMessage" },
        { "/Error", false, "ErrorMessage" },
    };

    public static TheoryData<string> Sources() => new()
    {
        "AccessDeniedPage.razor",
        "NotFoundPage.razor",
        "ErrorPage.razor",
    };

    [Theory]
    [MemberData(nameof(Screens))]
    public async Task The_screen_renders_one_heading_inside_the_shared_row(
        string route,
        bool carriesGlyph,
        string messageKey)
    {
        var html = await RenderAsync(route);

        // Exactly one: FocusOnNavigate moves focus to the first <h1>.
        Assert.Equal(1, SharedMarkup.Occurrences(html, "<h1"));

        var head = PageHead.Match(html);

        Assert.True(head.Success, $"{route} renders no heading row.");
        Assert.Contains("<h1", head.Groups["body"].Value, StringComparison.Ordinal);

        Assert.Matches(ClassToken("mb-4"), head.Groups["classes"].Value);

        Assert.Equal(carriesGlyph, head.Groups["body"].Value.Contains("<svg", StringComparison.Ordinal));

        // Decoded: the default HTML encoder writes non-Latin characters as numeric references. Matched by
        // catalogue text, not by tag, because "<p" also prefixes the icon set's "<path".
        var text = WebUtility.HtmlDecode(html);
        var message = UiTextValue(messageKey);

        Assert.Contains(
            Paragraph.Matches(text),
            paragraph => paragraph.Groups["body"].Value.Contains(message, StringComparison.Ordinal));

        Assert.DoesNotContain(
            Subheading.Matches(text),
            subheading => subheading.Groups["body"].Value.Contains(message, StringComparison.Ordinal));

        // Scoped to btn-link: NavMenu renders its own anchors on every page.
        Assert.Equal(1, SharedMarkup.Occurrences(html, "btn-link"));

        var back = SharedMarkup.ElementWithClass(html, "a", "btn-link");

        Assert.Contains("<svg", back, StringComparison.Ordinal);
        Assert.True(
            SharedMarkup.IsUkrainian(SharedMarkup.TextOf(WebUtility.HtmlDecode(back))),
            $"The way out on {route} renders a glyph and no word.");
    }

    [Fact]
    public async Task The_error_page_reports_a_failure_rather_than_offering_to_delete_something()
    {
        var html = await RenderAsync("/Error");

        var heading = Heading.Match(html);

        Assert.True(heading.Success, "The error page renders no classed <h1>.");

        var classes = heading.Groups["classes"].Value;

        Assert.DoesNotMatch(ClassToken("text-danger"), classes);
        Assert.Matches(ClassToken("dt-error-heading"), classes);

        var text = WebUtility.HtmlDecode(html);

        Assert.Contains(UiTextValue("ErrorRequestId"), text, StringComparison.Ordinal);

        Assert.Matches(
            new Regex(
                @"<code\b[^>]*\bclass=""[^""]*\bdt-type-code\b",
                RegexOptions.None,
                TimeSpan.FromSeconds(5)),
            html);

        // Tied to the anchor: <base href="/"> would satisfy a page-wide search.
        Assert.Matches(
            new Regex(
                @"<a\b[^>]*\bclass=""[^""]*\bbtn-link\b[^""]*""[^>]*\bhref=""/""",
                RegexOptions.None,
                TimeSpan.FromSeconds(5)),
            html);
    }

    [Fact]
    public void The_failure_heading_wears_the_feedback_colour_rather_than_the_action_one()
    {
        var css = WithoutComments(SharedMarkup.ReadComponent("Pages", "Errors", "ErrorPage.razor.css"));

        Assert.Matches(
            new Regex(
                @"\.dt-error-heading\s*\{[^}]*color:\s*var\(--dt-danger-text\)",
                RegexOptions.Singleline,
                TimeSpan.FromSeconds(5)),
            css);

        // The <h1> is this component's own element; through ::deep the rule would match nothing.
        Assert.DoesNotContain("::deep", css, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Sources))]
    public void The_screen_stays_statically_rendered(string fileName)
    {
        // Prerendering is load-bearing: without it these pages render nothing until a circuit connects,
        // and Error's HttpContext (its only RequestId source) does not resolve.
        var page = SharedMarkup.ReadComponent("Pages", fileName);

        Assert.Contains("@attribute [ExcludeFromInteractiveRouting]", page, StringComparison.Ordinal);

        var head = PageHead.Match(page);

        Assert.True(head.Success, $"{fileName} writes no heading row of its own.");
        Assert.Matches(ClassToken("mb-4"), head.Groups["classes"].Value);
    }

    private static Regex ClassToken(string name) => new(
        @"(?<![\w-])" + Regex.Escape(name) + @"(?![\w-])",
        RegexOptions.None,
        TimeSpan.FromSeconds(5));

    private static string WithoutComments(string css) =>
        Regex.Replace(css, @"/\*.*?\*/", " ", RegexOptions.Singleline, TimeSpan.FromSeconds(5));

    private static string UiTextValue(string key)
    {
        var path = Path.Combine(
            RepositoryLayout.ProjectDirectory("DriveTrack.Web"), "Resources", "UiText.resx");

        var value = XDocument.Load(path)
            .Root!
            .Elements("data")
            .FirstOrDefault(element => element.Attribute("name")?.Value == key)
            ?.Element("value")
            ?.Value;

        Assert.False(string.IsNullOrEmpty(value), $"UiText.resx has no '{key}'.");

        return value!;
    }

    private async Task<string> RenderAsync(string route)
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var factory = await ApiFactory.CreateAsync(
            postgres.ConnectionString, cancellationToken, useProbeAuthentication: false);

        using var client = factory.CreateClient();
        using var response = await client.GetAsync(new Uri(route, UriKind.Relative), cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return await response.Content.ReadAsStringAsync(cancellationToken);
    }
}
