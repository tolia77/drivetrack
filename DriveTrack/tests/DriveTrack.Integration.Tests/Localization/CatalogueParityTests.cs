using System.Globalization;
using System.Resources;
using System.Xml.Linq;
using DriveTrack.Application;
using DriveTrack.Integration.Tests.Persistence;
using DriveTrack.Integration.Tests.Support;
using DriveTrack.Web.Resources;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;

namespace DriveTrack.Integration.Tests.Localization;

// EmailText has no English satellite on purpose: that keeps client mail Ukrainian whatever the
// worker thread's culture.
public class CatalogueParityTests(PostgresFixture postgres)
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

    public static TheoryData<string, string> Catalogues() => new()
    {
        { "UiText.resx", "UiText.en.resx" },
        { "ErrorMessages.resx", "ErrorMessages.en.resx" },
        { "FieldNames.resx", "FieldNames.en.resx" },
    };

    [Theory]
    [MemberData(nameof(Catalogues))]
    public void Every_key_in_a_neutral_catalogue_has_an_English_counterpart(string neutral, string english)
    {
        var missing = KeysOf(neutral)
            .Except(KeysOf(english), StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.True(
            missing.Length == 0,
            $"{english} is missing {missing.Length} key(s) the neutral catalogue has, which would "
                + $"render in Ukrainian to an English reader: {string.Join(", ", missing)}");
    }

    [Theory]
    [MemberData(nameof(Catalogues))]
    public void Every_key_in_an_English_catalogue_has_a_neutral_counterpart(string neutral, string english)
    {
        var orphans = KeysOf(english)
            .Except(KeysOf(neutral), StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.True(
            orphans.Length == 0,
            $"{english} holds {orphans.Length} key(s) the neutral catalogue does not, so either the "
                + $"entry is dead or the Ukrainian translation was never written: {string.Join(", ", orphans)}");
    }

    [Theory]
    [MemberData(nameof(Catalogues))]
    public void No_catalogue_holds_the_same_key_twice(string neutral, string english)
    {
        // Sets hide duplicates, and two entries under one name silently resolve to the last.
        foreach (var file in new[] { neutral, english })
        {
            var names = Entries(file).Select(entry => entry.Key).ToArray();

            Assert.Equal(names.Length, names.Distinct(StringComparer.Ordinal).Count());
        }
    }

    [Fact]
    public async Task Every_UiText_key_resolves_to_its_English_value_under_an_English_culture()
    {
        // Source parity can't prove the satellite assembly ships, so ask the real localizer under en-US.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await ApiFactory.CreateAsync(postgres.ConnectionString, cancellationToken);

        using var scope = factory.Services.CreateScope();
        var localizer = scope.ServiceProvider.GetRequiredService<IStringLocalizer<UiText>>();

        var expected = Entries("UiText.en.resx")
            .ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);

        Assert.NotEmpty(expected);

        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = English;

        try
        {
            var wrong = expected
                .Where(entry => !string.Equals(localizer[entry.Key].Value, entry.Value, StringComparison.Ordinal))
                .Select(entry => entry.Key)
                .Order(StringComparer.Ordinal)
                .ToArray();

            Assert.True(
                wrong.Length == 0,
                "These keys did not resolve to the English catalogue's value under en-US, so the "
                    + $"satellite assembly is not reaching the host: {string.Join(", ", wrong)}");
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public async Task A_key_with_no_translation_falls_back_to_its_Ukrainian_value_rather_than_its_own_name()
    {
        // fr-FR has no satellite, so it misses like a hole in the English catalogue would; the answer must be
        // Ukrainian, never the key.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await ApiFactory.CreateAsync(postgres.ConnectionString, cancellationToken);

        using var scope = factory.Services.CreateScope();
        var localizer = scope.ServiceProvider.GetRequiredService<IStringLocalizer<UiText>>();

        var neutral = Entries("UiText.resx");

        Assert.NotEmpty(neutral);

        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("fr-FR");

        try
        {
            foreach (var (key, value) in neutral)
            {
                var resolved = localizer[key];

                Assert.False(
                    resolved.ResourceNotFound,
                    $"UiText.{key} ran off the end of the fallback chain and would render as its own name.");

                Assert.Equal(value, resolved.Value);
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public void The_mail_catalogue_ships_no_English_satellite()
    {
        var resources = new DirectoryInfo(Path.Combine(
            RepositoryLayout.ProjectDirectory("DriveTrack.Application"),
            "Resources"));

        var satellites = resources
            .GetFiles("EmailText.*.resx")
            .Select(file => file.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.True(
            satellites.Length == 0,
            "The mail is Ukrainian for every recipient, and the absence of a satellite is what "
                + $"makes it so: {string.Join(", ", satellites)}");
    }

    [Fact]
    public void The_mail_resolves_Ukrainian_under_an_English_ambient_culture()
    {
        // The side-effect worker composes mail on its own thread, so an en-US thread must still get Ukrainian.
        var resources = new ResourceManager(
            "DriveTrack.Application.Resources.EmailText",
            ApplicationAssembly.Assembly);

        var expected = EmailEntries();

        Assert.NotEmpty(expected);

        // Set on the thread with no culture argument: production reads the ambient CurrentUICulture.
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = English;

        try
        {
            foreach (var (key, value) in expected)
            {
                var resolved = resources.GetString(key);

                Assert.Equal(value, resolved);

                Assert.True(
                    resolved!.Any(character => character is >= 'Ѐ' and <= 'ӿ'),
                    $"EmailText.{key} resolved to '{resolved}' under en-US, which is not Ukrainian.");
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    private static HashSet<string> KeysOf(string fileName) =>
        Entries(fileName).Select(entry => entry.Key).ToHashSet(StringComparer.Ordinal);

    private static (string Key, string Value)[] Entries(string fileName) =>
        Read(Path.Combine(
            RepositoryLayout.ProjectDirectory("DriveTrack.Web"),
            "Resources",
            fileName));

    private static (string Key, string Value)[] EmailEntries() =>
        Read(Path.Combine(
            RepositoryLayout.ProjectDirectory("DriveTrack.Application"),
            "Resources",
            "EmailText.resx"));

    private static (string Key, string Value)[] Read(string path) =>
        XDocument.Load(path)
            .Root!
            .Elements("data")
            .Select(element => (
                Key: element.Attribute("name")?.Value ?? string.Empty,
                Value: element.Element("value")?.Value ?? string.Empty))
            .ToArray();
}
