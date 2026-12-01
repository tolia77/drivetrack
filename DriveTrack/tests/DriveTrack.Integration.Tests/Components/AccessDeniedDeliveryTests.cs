using System.Net;
using System.Xml.Linq;
using DriveTrack.Integration.Tests.Persistence;
using DriveTrack.Integration.Tests.Support;

namespace DriveTrack.Integration.Tests.Components;

public class AccessDeniedDeliveryTests(PostgresFixture postgres)
{
    [Fact]
    public async Task An_anonymous_caller_is_served_the_explanation_and_a_route_back()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await ApiFactory.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(
            new Uri("/access-denied", UriKind.Relative),
            cancellationToken);

        // A redirect to sign-in here would loop.
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        Assert.Contains("<h1", body, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(@"href=""/""", body, StringComparison.Ordinal);

        // Decoded: the default HTML encoder writes non-Latin characters as numeric references.
        var text = WebUtility.HtmlDecode(body);

        Assert.Contains(UiTextValue("AccessDeniedTitle"), text, StringComparison.Ordinal);
        Assert.Contains(UiTextValue("AccessDeniedMessage"), text, StringComparison.Ordinal);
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
