using System.Text.RegularExpressions;
using DriveTrack.Integration.Tests.Support;
using DriveTrack.Web.Components.Shared.DesignSystem;

namespace DriveTrack.Integration.Tests.Components;

public class SharedComponentTests
{
    private static readonly Regex PaintAttribute = new(
        @"\b(?:fill|stroke|stop-color|flood-color|lighting-color)\s*=\s*""(?<value>[^""]*)""",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    [Fact]
    public void There_are_shared_components_to_scan()
    {
        Assert.NotEmpty(SharedMarkup.SharedComponents());
    }

    [Fact]
    public void An_icon_takes_its_colour_from_the_text_it_sits_beside()
    {
        var offenders = new List<string>();

        foreach (var path in SharedMarkup.SharedComponents())
        {
            foreach (Match paint in PaintAttribute.Matches(File.ReadAllText(path)))
            {
                var value = paint.Groups["value"].Value.Trim();

                if (!string.Equals(value, "currentColor", StringComparison.Ordinal)
                    && !string.Equals(value, "none", StringComparison.Ordinal))
                {
                    offenders.Add($"{Path.GetFileName(path)}: {paint.Value}");
                }
            }
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void Every_named_icon_is_actually_drawn()
    {
        var markup = SharedMarkup.ReadShared("Icon.razor");

        var undrawn = Enum.GetValues<IconName>()
            .Where(name => !markup.Contains($"Name == IconName.{name}", StringComparison.Ordinal))
            .Select(name => name.ToString())
            .ToArray();

        Assert.Empty(undrawn);

        var drawn = Regex.Matches(
                markup,
                @"Name == IconName\.(?<name>[A-Za-z]+)",
                RegexOptions.None,
                TimeSpan.FromSeconds(5))
            .Select(match => match.Groups["name"].Value)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(Enum.GetValues<IconName>().Length, drawn.Length);
    }

    [Fact]
    public async Task The_two_sort_directions_are_drawn_as_two_different_shapes()
    {
        // Rendered and compared by drawn path: no other check notices both sort directions drawing one chevron.
        var ascending = PathsOf(await RenderIconAsync(IconName.SortAscending));
        var descending = PathsOf(await RenderIconAsync(IconName.SortDescending));

        Assert.NotEmpty(ascending);
        Assert.NotEmpty(descending);
        Assert.NotEqual(ascending, descending);

        Assert.NotEqual(PathsOf(await RenderIconAsync(IconName.Sort)), ascending);
        Assert.NotEqual(PathsOf(await RenderIconAsync(IconName.Sort)), descending);
    }

    private static Task<string> RenderIconAsync(IconName name) =>
        ComponentRenderer.RenderAsync<Icon>(new Dictionary<string, object?> { ["Name"] = name });

    private static string PathsOf(string svg) => string.Join(
        "|",
        PathData.Matches(svg).Select(match => match.Groups["d"].Value));

    private static readonly Regex PathData = new(
        @"\bd\s*=\s*""(?<d>[^""]+)""",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    [Fact]
    public void The_icon_markup_is_inline_and_needs_no_second_stylesheet()
    {
        var markup = SharedMarkup.ReadShared("Icon.razor");

        Assert.Contains(@"viewBox=""0 0 24 24""", markup, StringComparison.Ordinal);
        Assert.Contains(@"aria-hidden=""true""", markup, StringComparison.Ordinal);
        Assert.Contains(@"focusable=""false""", markup, StringComparison.Ordinal);

        Assert.DoesNotContain("<img", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("class=\"bi", markup, StringComparison.Ordinal);
    }

    [Fact]
    public void The_shared_vocabulary_lives_in_one_folder()
    {
        var strays = Directory
            .GetFiles(SharedMarkup.ComponentsDirectory, "*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".razor", StringComparison.OrdinalIgnoreCase))
            .Where(path => Path.GetFileName(path).StartsWith("Dt", StringComparison.Ordinal))
            .Where(path => !path.StartsWith(SharedMarkup.SharedDirectory, StringComparison.Ordinal))
            .Select(Path.GetFileName)
            .ToArray();

        Assert.Empty(strays);

        foreach (var expected in new[]
                 {
                     "Icon.razor", "DtDialog.razor", "DtConfirmDialog.razor",
                     "DtDataTable.razor", "DtMap.razor",
                 })
        {
            Assert.True(
                File.Exists(Path.Combine(SharedMarkup.DesignSystemDirectory, expected)),
                $"Components/Shared/DesignSystem/{expected} is missing.");
        }
    }

    [Fact]
    public void No_new_shared_component_declares_an_error_boundary_of_its_own()
    {
        // A second ErrorBoundary would catch failures before the shared session-expiry handler sees them.
        var offenders = SharedMarkup.SharedComponents()
            .Where(path => !Path.GetFileName(path)
                .Equals("SessionExpiryBoundary.razor", StringComparison.Ordinal))
            .Where(path => File.ReadAllText(path).Contains("<ErrorBoundary", StringComparison.Ordinal))
            .Select(Path.GetFileName)
            .ToArray();

        Assert.Empty(offenders);
    }

    [Fact]
    public void No_shared_component_reaches_for_a_second_dialog_implementation()
    {
        var offenders = SharedMarkup.SharedComponents()
            .Where(path =>
            {
                var source = File.ReadAllText(path);

                return source.Contains("data-bs-", StringComparison.Ordinal)
                    || source.Contains("modal fade", StringComparison.Ordinal);
            })
            .Select(Path.GetFileName)
            .ToArray();

        Assert.Empty(offenders);
    }

    [Fact]
    public void A_shared_component_binds_to_a_DTO_rather_than_to_a_domain_entity()
    {
        var map = SharedMarkup.ReadShared("DtMap.razor");

        Assert.Contains("MapLocation", map, StringComparison.Ordinal);

        var offenders = SharedMarkup.SharedComponents()
            .Where(path => File.ReadAllText(path)
                .Contains("DriveTrack.Domain", StringComparison.Ordinal))
            .Select(Path.GetFileName)
            .ToArray();

        Assert.Empty(offenders);
    }
}
