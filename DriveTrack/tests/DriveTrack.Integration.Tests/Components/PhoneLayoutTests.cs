using System.Text.RegularExpressions;
using DriveTrack.Integration.Tests.Support;

namespace DriveTrack.Integration.Tests.Components;

// Asserts the join between a screen's wrapper class and the theme's collapse: dropping either leaves
// the rows a table on a phone with every other test green.
public class PhoneLayoutTests
{
    private const string OptIn = "dt-table-cards";

    // Directory is blank for screens directly under Pages; Path.Combine drops an empty segment.
    public static TheoryData<string, string, string, string> Screens() => new()
    {
        { "Vehicles", "", "dt-vehicles", "dt-vehicle-label" },
        { "Drivers", "", "dt-drivers", "dt-driver-label" },
        { "Shifts", "", "dt-shifts", "dt-shift-label" },
        { "MyShifts", "", "dt-my-shifts", "dt-shift-label" },
        { "Deliveries", "", "dt-deliveries", "dt-delivery-label" },
        { "MyDeliveries", "", "dt-my-deliveries", "dt-my-delivery-label" },
        { "Clients", "Admin", "dt-clients", "dt-client-label" },
        { "Dispatchers", "Admin", "dt-dispatchers", "dt-dispatcher-label" },
        { "Notifications", "Admin", "dt-notifications", "dt-notification-label" },
        { "Reviews", "", "dt-reviews", "dt-review-label" },
    };

    [Theory]
    [MemberData(nameof(Screens))]
    public async Task The_phone_collapse_is_opted_into_on_a_wrapper_the_screen_really_renders(
        string screen,
        string directory,
        string wrapper,
        string label)
    {
        var html = await RenderAsync(screen);

        var classes = ClassesOf(html, wrapper);

        Assert.Contains(OptIn, classes);

        var body = BodyOf(html, wrapper);

        Assert.Contains("dt-table-scroll", body, StringComparison.Ordinal);
        Assert.Contains("dt-table-row", body, StringComparison.Ordinal);

        var css = SharedMarkup.ReadComponent("Pages", directory, screen + "Page.razor.css");

        Assert.Contains($".{wrapper} .{label}", css, StringComparison.Ordinal);

        // Read over the rules, not the file, so a comment mentioning thead does not fail the test.
        Assert.DoesNotContain("thead", WithoutComments(css), StringComparison.Ordinal);
    }

    // The breakpoint is read as the Sass expression, so inlining 640.98px fails here.
    [Fact]
    public void The_collapse_is_stated_once_in_the_theme_at_the_token_breakpoint()
    {
        var theme = Theme();
        var block = PhoneBlockCarrying(theme, "." + OptIn);

        Assert.Contains($".{OptIn} thead", block, StringComparison.Ordinal);
        Assert.Contains($".{OptIn} table,", block, StringComparison.Ordinal);
        Assert.Contains($".{OptIn} div.dt-table-scroll", block, StringComparison.Ordinal);
        Assert.Contains($".{OptIn} tr.dt-table-row", block, StringComparison.Ordinal);
        Assert.Contains($".{OptIn} tr.dt-table-row td", block, StringComparison.Ordinal);
        Assert.Contains($".{OptIn} tr.dt-table-row td.dt-table-actions", block, StringComparison.Ordinal);
        Assert.Contains($".{OptIn} tr.dt-table-row td.dt-table-window", block, StringComparison.Ordinal);
        Assert.Contains($".{OptIn} tr.dt-table-row td:empty", block, StringComparison.Ordinal);
        Assert.Contains($".{OptIn} tr.dt-table-row .btn", block, StringComparison.Ordinal);

        Assert.Contains($".{OptIn} tr.dt-table-empty .btn", block, StringComparison.Ordinal);

        Assert.Single(Regex.Matches(
            theme,
            @"\." + OptIn + @"\s+thead",
            RegexOptions.None,
            TimeSpan.FromSeconds(5)));
    }

    // .dt-page-head appears on screens without tables, so its floor must sit outside the collapse block.
    [Fact]
    public void The_heading_action_clears_the_thumb_floor_from_a_block_of_its_own()
    {
        var theme = Theme();
        var block = PhoneBlockCarrying(theme, ".dt-page-head .btn");

        Assert.Contains("min-height: var(--dt-touch-target)", block, StringComparison.Ordinal);

        Assert.DoesNotContain("." + OptIn, block, StringComparison.Ordinal);
    }

    // Safari zooms into a focused field under 16px, and the body text is 14px.
    [Fact]
    public void A_field_is_set_large_enough_on_a_phone_that_focusing_it_does_not_zoom_the_page()
    {
        var block = PhoneBlockCarrying(Theme(), ".form-select");

        Assert.Contains(".form-control", block, StringComparison.Ordinal);
        Assert.Contains(".dt-lang__select", block, StringComparison.Ordinal);
        Assert.Contains("font-size: var(--dt-control-font-size-phone)", block, StringComparison.Ordinal);

        var compiled = File.ReadAllText(Path.Combine(
            RepositoryLayout.ProjectDirectory("DriveTrack.Web"), "wwwroot", "css", "app.css"));

        Assert.Matches(@"--dt-control-font-size-phone:\s*1rem\b", compiled);
    }

    // A bare 1fr track will not shrink below min-content, which once made the page 427px wide on a 375px phone.
    [Fact]
    public void The_landing_grids_can_shrink_and_the_hero_scene_fits_its_column()
    {
        var stylesheets = new[] { SharedMarkup.ReadComponent("Pages", "HomePage.razor.css") }
            .Concat(Directory.GetFiles(
                    Path.Combine(SharedMarkup.ComponentsDirectory, "Illustrations"),
                    "*.razor.css")
                .Select(File.ReadAllText))
            .Select(WithoutComments)
            .ToArray();

        Assert.True(stylesheets.Length > 1, "No illustration stylesheets were found to check.");

        foreach (var css in stylesheets)
        {
            Assert.DoesNotMatch(@"grid-template-columns:[^;]*(?<!minmax\(0,\s*)\b1fr", css);
        }

        var scene = WithoutComments(SharedMarkup.ReadComponent("Illustrations", "LandingHeroScene.razor.css"));

        Assert.Matches(@"\.dt-pic-scene\s*\{[^}]*\bwidth:\s*100%;[^}]*max-width:\s*600px", scene);

        var phone = scene[scene.IndexOf("@media (max-width: 640.98px)", StringComparison.Ordinal)..];

        Assert.Matches(@"\.dt-pic-map,\s*\.dt-pic-mini\s*\{[^}]*position:\s*static;[^}]*width:\s*100%", phone);
        Assert.Matches(@"\.dt-pic-chip,\s*\.dt-pic-proof,[^{]*\{\s*display:\s*none", phone);
    }

    // Found by selector, not position, and walked over comment-stripped rules because comments contain braces.
    private static string PhoneBlockCarrying(string theme, string selector)
    {
        const string Query = "@media (max-width: $dt-breakpoint-phone-max)";

        for (var start = theme.IndexOf(Query, StringComparison.Ordinal);
             start >= 0;
             start = theme.IndexOf(Query, start + Query.Length, StringComparison.Ordinal))
        {
            var open = theme.IndexOf('{', start);
            var depth = 0;

            for (var index = open; index < theme.Length; index++)
            {
                if (theme[index] == '{')
                {
                    depth++;
                }
                else if (theme[index] == '}' && --depth == 0)
                {
                    var block = theme[start..(index + 1)];

                    if (block.Contains(selector, StringComparison.Ordinal))
                    {
                        return block;
                    }

                    break;
                }
            }
        }

        Assert.Fail($"_theme.scss states no '{Query}' block carrying '{selector}'.");

        return string.Empty;
    }

    private static string Theme() => WithoutComments(File.ReadAllText(Path.Combine(
        RepositoryLayout.ProjectDirectory("DriveTrack.Web"), "Styles", "_theme.scss")));

    private static string WithoutComments(string css) => Regex.Replace(
        Regex.Replace(css, @"/\*.*?\*/", " ", RegexOptions.Singleline, TimeSpan.FromSeconds(5)),
        @"//[^\n]*",
        " ",
        RegexOptions.None,
        TimeSpan.FromSeconds(5));

    private static string[] ClassesOf(string html, string wrapper)
    {
        var start = Opening(wrapper).Match(html);

        Assert.True(start.Success, $@"The screen renders no <div class=""{wrapper}"">.");

        var attribute = Regex.Match(
            start.Value,
            @"class=""(?<classes>[^""]*)""",
            RegexOptions.Singleline | RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(5));

        return attribute.Groups["classes"].Value.Split(
            ' ',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    // Bounded by [\w-] rather than \b, since \b matches inside names like dt-reviews-empty.
    private static Regex Opening(string wrapper) => new(
        $@"<div\b[^>]*\bclass=""[^""]*(?<![\w-]){Regex.Escape(wrapper)}(?![\w-])[^""]*""[^>]*>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    // Walked to the wrapper's own closing tag; a non-greedy match would stop at a nested div.
    internal static string BodyOf(string html, string wrapper)
    {
        var start = Opening(wrapper).Match(html);

        Assert.True(start.Success, $@"The screen renders no <div class=""{wrapper}"">.");

        var body = start.Index + start.Length;
        var depth = 1;

        var tags = new Regex(
            @"<(?<close>/?)div\b[^>]*>",
            RegexOptions.Singleline | RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(5));

        foreach (Match tag in tags.Matches(html, body))
        {
            depth += tag.Groups["close"].Value.Length == 0 ? 1 : -1;

            if (depth == 0)
            {
                return html[body..tag.Index];
            }
        }

        Assert.Fail($@"The <div class=""{wrapper}""> is never closed.");

        return string.Empty;
    }

    private static Task<string> RenderAsync(string screen) => screen switch
    {
        "Vehicles" => FleetScreenTests.RenderVehiclesAsync(),
        "Drivers" => FleetScreenTests.RenderDriversAsync(),
        "Shifts" => ShiftScreenTests.RenderRosterAsync(),
        "MyShifts" => ShiftScreenTests.RenderOwnAsync(ShiftScreenTests.Roster),
        "Deliveries" => DeliveryScreenTests.RenderBoardAsync(),
        "MyDeliveries" => DeliveryScreenTests.RenderOwnDeliveriesAsync(),
        "Clients" => AdministrationScreenTests.RenderClientsAsync(),
        "Dispatchers" => AdministrationScreenTests.RenderDispatchersAsync(),
        "Notifications" => NotificationScreenTests.RenderLogAsync(),
        "Reviews" => ReviewScreenTests.RenderReviewsAsync(),
        _ => throw new ArgumentOutOfRangeException(nameof(screen), screen, "No such screen."),
    };
}
