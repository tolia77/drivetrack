using System.Text.RegularExpressions;

namespace DriveTrack.Integration.Tests.Components;

// Read as source: scoped stylesheets are not in the rendered response, and DesignTokenTests never
// checks which declaration a selector carries.
public class SubFlowStylesheetTests
{
    // Gated to phones because this panel also opens on the desktop dispatch board. The select is
    // DtSelect's, so its selector needs ::deep.
    [Fact]
    public void The_timeline_panels_controls_clear_the_thumb_floor_on_a_phone()
    {
        var css = WithoutComments(SharedMarkup.ReadComponent("Pages", "Deliveries", "DeliveryTimeline.razor.css"));

        var query = PhoneQuery.Match(css);

        Assert.True(query.Success, "The timeline stylesheet states no phone breakpoint.");

        foreach (var selector in new[]
                 {
                     @"::deep\s+\.dt-timeline-next-status",
                     @"\.dt-timeline-note-input",
                     @"\.dt-timeline-submit",
                     @"\.dt-timeline-cancel",
                 })
        {
            Assert.Matches(
                new Regex(
                    selector + @"\b[^{]*\{[^}]*min-height:\s*var\(--dt-touch-target\)",
                    RegexOptions.Singleline,
                    TimeSpan.FromSeconds(5)),
                query.Value);
        }
    }

    // `anywhere`, not `break-word`: only `anywhere` lets an intrinsic width shrink in flex and 1fr tracks.
    [Theory]
    [InlineData("DeliveryTimeline.razor.css", "dt-timeline-actor")]
    [InlineData("ProofView.razor.css", "dt-proof-facts dd")]
    public void A_value_with_nowhere_to_break_breaks_anyway(string file, string selector)
    {
        var css = WithoutComments(SharedMarkup.ReadComponent("Pages", file));

        Assert.Matches(
            new Regex(
                @"\." + Regex.Escape(selector).Replace(@"\ ", " ") + @"[^{]*\{[^}]*overflow-wrap:\s*anywhere",
                RegexOptions.Singleline,
                TimeSpan.FromSeconds(5)),
            css);
    }

    private static readonly Regex PhoneQuery = new(
        @"@media\s*\(max-width:\s*640\.98px\)\s*\{(?<body>.*)\}",
        RegexOptions.Singleline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static string WithoutComments(string css) =>
        Regex.Replace(css, @"/\*.*?\*/", " ", RegexOptions.Singleline, TimeSpan.FromSeconds(5));
}
