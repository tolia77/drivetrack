using System.Net;
using System.Xml.Linq;
using DriveTrack.Integration.Tests.Persistence;
using DriveTrack.Integration.Tests.Support;

namespace DriveTrack.Integration.Tests.Components;

public class NotFoundDeliveryTests(PostgresFixture postgres)
{
    [Fact]
    public async Task An_unrouted_url_renders_the_not_found_page_inside_the_shell()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await ApiFactory.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(
            new Uri("/no-such-screen-exists", UriKind.Relative),
            cancellationToken);

        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        Assert.False(string.IsNullOrWhiteSpace(body), "An unrouted URL returned an empty body.");

        Assert.Contains("<html", body, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("dt-nav__brand", body, StringComparison.Ordinal);

        Assert.Contains("<h1", body, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(@"href=""/""", body, StringComparison.Ordinal);

        // Decoded first: the default encoder escapes every non-Latin character.
        var text = WebUtility.HtmlDecode(body);

        Assert.Contains(UiTextValue("NotFoundTitle"), text, StringComparison.Ordinal);
        Assert.Contains(UiTextValue("BackToHome"), text, StringComparison.Ordinal);
    }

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
}
