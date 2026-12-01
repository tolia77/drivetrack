using System.Net;
using System.Text.RegularExpressions;
using DriveTrack.Integration.Tests.Persistence;
using DriveTrack.Integration.Tests.Support;

namespace DriveTrack.Integration.Tests.Design;

// Asks the running app: the stylesheet is build output with a runtime-fingerprinted href, so reading
// the disk cannot prove it is served.
public class ThemeDeliveryTests(PostgresFixture postgres)
{
    private static readonly Regex StylesheetHref = new(
        @"href\s*=\s*[""'](?<href>[^""']*css/app[^""']*\.css)[""']",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    [Fact]
    public async Task The_theme_the_shell_links_is_served_and_carries_the_tokens()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await ApiFactory.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        using var shellResponse = await client.GetAsync(
            new Uri("/does-not-exist", UriKind.Relative),
            cancellationToken);

        var shell = await shellResponse.Content.ReadAsStringAsync(cancellationToken);
        var href = StylesheetHref.Match(shell);

        Assert.True(
            href.Success,
            "The rendered shell links no css/app*.css. `@Assets` resolves to nothing when the "
                + "Sass output is missing from the static web asset manifest, and it fails "
                + $"silently rather than throwing. Shell was:{Environment.NewLine}{shell}");

        using var themeResponse = await client.GetAsync(
            new Uri(href.Groups["href"].Value.TrimStart('/'), UriKind.Relative),
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, themeResponse.StatusCode);

        var theme = await themeResponse.Content.ReadAsStringAsync(cancellationToken);

        Assert.Contains("--dt-action-create", theme, StringComparison.Ordinal);
    }
}
