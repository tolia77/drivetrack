using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using System.Xml.Linq;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Integration.Tests.Persistence;
using DriveTrack.Integration.Tests.Support;
using DriveTrack.Web.Resources;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;

namespace DriveTrack.Integration.Tests.Localization;

// Only the culture cookie selects a language; Accept-Language and the query string are ignored.
public class LocalizationTests(PostgresFixture postgres)
{
    private static readonly CultureInfo Ukrainian = CultureInfo.GetCultureInfo("uk-UA");

    private static readonly string[] ResourceFiles =
        ["ErrorMessages.resx", "FieldNames.resx", "UiText.resx"];

    private static readonly string[] EnglishResourceFiles =
        ["ErrorMessages.en.resx", "FieldNames.en.resx", "UiText.en.resx"];

    // The endonyms (УК, EN) appear in both catalogues so readers can find their own language; they are
    // exempt from the language guards.
    private static readonly string[] EndonymKeys = ["LanguageUkrainian", "LanguageEnglish"];

    private static readonly string[] ExampleValueKeys = ["PhoneNumberPlaceholder"];

    private const string BrandName = "DriveTrack";

    public static TheoryData<string> EnglishCatalogues() => [.. EnglishResourceFiles];

    [Fact]
    public async Task The_culture_cookie_selects_the_language_and_an_Accept_Language_header_still_does_not()
    {
        // The header is sent on both requests: without the cookie, an English Accept-Language still gets Ukrainian.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await ApiFactory.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        using (var request = new HttpRequestMessage(
            HttpMethod.Get,
            new Uri("/api/probe/culture", UriKind.Relative)))
        {
            request.Headers.Add("Accept-Language", "en-US");

            using var response = await client.SendAsync(request, cancellationToken);
            var envelope = await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken);

            Assert.NotNull(envelope);

            var data = envelope.RootElement.GetProperty("data");

            Assert.Equal("uk-UA", data.GetProperty("culture").GetString());
            Assert.Equal("uk-UA", data.GetProperty("uiCulture").GetString());
        }

        using (var request = new HttpRequestMessage(
            HttpMethod.Get,
            new Uri("/api/probe/culture?culture=en-US&ui-culture=en-US", UriKind.Relative)))
        {
            // Exact QueryStringRequestCultureProvider parameter names, so this fails if it is ever re-added.
            using var response = await client.SendAsync(request, cancellationToken);
            var envelope = await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken);

            Assert.NotNull(envelope);

            var data = envelope.RootElement.GetProperty("data");

            Assert.Equal("uk-UA", data.GetProperty("culture").GetString());
            Assert.Equal("uk-UA", data.GetProperty("uiCulture").GetString());
        }

        using (var request = new HttpRequestMessage(
            HttpMethod.Get,
            new Uri("/api/probe/culture", UriKind.Relative)))
        {
            // Ukrainian in the header and English in the cookie, so the two cannot both be
            // satisfied by the same answer: only the cookie may win.
            request.Headers.Add("Accept-Language", "uk-UA");
            request.Headers.Add("Cookie", CultureCookie.Header("en-US"));

            using var response = await client.SendAsync(request, cancellationToken);
            var envelope = await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken);

            Assert.NotNull(envelope);

            var data = envelope.RootElement.GetProperty("data");

            Assert.Equal("en-US", data.GetProperty("culture").GetString());
            Assert.Equal("en-US", data.GetProperty("uiCulture").GetString());
        }
    }

    [Fact]
    public async Task Every_error_code_resolves_through_the_localizer()
    {
        // IStringLocalizer returns the key itself when a resource is missing.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await ApiFactory.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        using var scope = factory.Services.CreateScope();
        var localizer = scope.ServiceProvider.GetRequiredService<IStringLocalizer<ErrorMessages>>();

        var offenders = Enum.GetValues<ErrorCode>()
            .Select(code => localizer[code.ToString()])
            .Where(localized => localized.ResourceNotFound)
            .Select(localized => localized.Name)
            .ToArray();

        Assert.Empty(offenders);
    }

    [Theory]
    [InlineData("ErrorMessages.resx")]
    [InlineData("FieldNames.resx")]
    [InlineData("UiText.resx")]
    public void Every_resource_value_is_written_in_Ukrainian(string fileName)
    {
        var offenders = Guarded(fileName)
            .Where(entry => !entry.Value.Any(IsCyrillic))
            .Select(entry => entry.Key)
            .ToArray();

        Assert.Empty(offenders);
    }

    [Fact]
    public void No_resource_value_carries_an_English_word()
    {
        var offenders = ResourceFiles
            .SelectMany(file => Guarded(file).Select(entry => (File: file, entry.Key, entry.Value)))
            .Where(entry => HasLatinWord(entry.Value.Replace(BrandName, string.Empty, StringComparison.Ordinal)))
            .Select(entry => $"{entry.File}:{entry.Key}")
            .ToArray();

        Assert.Empty(offenders);
    }

    [Theory]
    [MemberData(nameof(EnglishCatalogues))]
    public void Every_English_resource_value_is_written_in_English(string fileName)
    {
        var offenders = Guarded(fileName)
            .Where(entry => !entry.Value.Any(char.IsAsciiLetter))
            .Select(entry => entry.Key)
            .ToArray();

        Assert.Empty(offenders);
    }

    [Fact]
    public void No_English_resource_value_carries_a_Cyrillic_letter()
    {
        // Stricter than the English-word rule: one Cyrillic letter fails, since `Ні` or mixed strings slip past
        // a run-length check.
        var offenders = EnglishResourceFiles
            .SelectMany(file => Guarded(file).Select(entry => (File: file, entry.Key, entry.Value)))
            .Where(entry => entry.Value.Any(IsCyrillic))
            .Select(entry => $"{entry.File}:{entry.Key}")
            .ToArray();

        Assert.Empty(offenders);
    }

    [Fact]
    public void The_Ukrainian_locale_formats_dates_and_numbers_its_own_way()
    {
        // Known values, not CurrentCulture, so missing ICU data fails rather than passing.
        var date = new DateOnly(2026, 9, 7);

        Assert.Equal("07.09.2026", date.ToString("d", Ukrainian));

        // A non-breaking space as the group separator and a comma as the decimal mark.
        var formatted = 1234.5m.ToString("N1", Ukrainian);

        Assert.Contains(",", formatted, StringComparison.Ordinal);
        Assert.DoesNotContain(".", formatted, StringComparison.Ordinal);
        Assert.StartsWith("1", formatted, StringComparison.Ordinal);
        Assert.EndsWith("234,5", formatted, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Every_key_the_components_ask_for_resolves()
    {
        // A renamed key, moved resx or added ResourcesPath all make IStringLocalizer return the key itself.
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await ApiFactory.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        using var scope = factory.Services.CreateScope();
        var localizer = scope.ServiceProvider.GetRequiredService<IStringLocalizer<UiText>>();

        var used = KeysUsedByComponents();

        Assert.NotEmpty(used);

        var unresolved = used
            .Where(key => localizer[key].ResourceNotFound)
            .Order()
            .ToArray();

        Assert.Empty(unresolved);
    }

    [Fact]
    public void Every_UiText_key_is_asked_for_by_a_component()
    {
        var used = KeysUsedByComponents();

        var unused = ValuesOf("UiText.resx")
            .Select(entry => entry.Key)
            .Where(key => !used.Contains(key))
            .Order()
            .ToArray();

        Assert.Empty(unused);
    }

    [Fact]
    public void Every_delivery_status_has_an_email_label_and_it_matches_the_screens()
    {
        // The status labels exist in both EmailText and UiText; this keeps the wording identical.
        var ui = ValuesOf("UiText.resx").ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);
        var email = EmailValues().ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);

        foreach (var status in Enum.GetValues<DeliveryStatus>())
        {
            var key = "Status" + status;

            Assert.True(email.ContainsKey(key), $"EmailText.resx has no entry for {key}.");
            Assert.True(ui.ContainsKey(key), $"UiText.resx has no entry for {key}.");
            Assert.Equal(ui[key], email[key]);
        }
    }

    [Fact]
    public void Every_email_template_is_written_in_Ukrainian()
    {
        var offenders = EmailValues()
            .Where(entry => !entry.Value.Any(IsCyrillic) || HasLatinWord(entry.Value))
            .Select(entry => entry.Key)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Empty(offenders);
    }

    [Fact]
    public void The_email_catalogue_carries_the_subject_and_body_the_notice_is_built_from()
    {
        // ResourceManager returns the key itself for a missing entry.
        var keys = EmailValues().Select(entry => entry.Key).ToHashSet(StringComparer.Ordinal);

        Assert.Contains("StatusChangeSubject", keys);
        Assert.Contains("StatusChangeBody", keys);

        var body = EmailValues().Single(entry => entry.Key == "StatusChangeBody").Value;

        Assert.Contains("{0}", body, StringComparison.Ordinal);
        Assert.Contains("{1}", body, StringComparison.Ordinal);
        Assert.Contains("{2}", body, StringComparison.Ordinal);
    }

    private static IEnumerable<(string Key, string Value)> EmailValues()
    {
        var path = Path.Combine(
            RepositoryLayout.ProjectDirectory("DriveTrack.Application"),
            "Resources",
            "EmailText.resx");

        return XDocument.Load(path)
            .Root!
            .Elements("data")
            .Select(element => (
                Key: element.Attribute("name")?.Value ?? string.Empty,
                Value: element.Element("value")?.Value ?? string.Empty))
            .ToArray();
    }

    // The leading @ is optional: keys are also requested from @code.
    private static HashSet<string> KeysUsedByComponents()
    {
        var components = Directory.GetFiles(
            Path.Combine(RepositoryLayout.ProjectDirectory("DriveTrack.Web"), "Components"),
            "*.razor",
            SearchOption.AllDirectories);

        var pattern = new System.Text.RegularExpressions.Regex(
            @"(?<![\w.])@?Localizer\[""([^""]+)""\]",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(5));

        return components
            .SelectMany(path => pattern.Matches(File.ReadAllText(path)).Cast<System.Text.RegularExpressions.Match>())
            .Select(match => match.Groups[1].Value)
            .ToHashSet(StringComparer.Ordinal);
    }

    private static IEnumerable<(string Key, string Value)> Guarded(string fileName) =>
        ValuesOf(fileName).Where(entry =>
            !EndonymKeys.Contains(entry.Key, StringComparer.Ordinal)
            && !ExampleValueKeys.Contains(entry.Key, StringComparer.Ordinal));

    private static IEnumerable<(string Key, string Value)> ValuesOf(string fileName)
    {
        var path = Path.Combine(
            RepositoryLayout.ProjectDirectory("DriveTrack.Web"),
            "Resources",
            fileName);

        return XDocument.Load(path)
            .Root!
            .Elements("data")
            .Select(element => (
                Key: element.Attribute("name")?.Value ?? string.Empty,
                Value: element.Element("value")?.Value ?? string.Empty))
            .ToArray();
    }

    private static bool IsCyrillic(char character) => character is >= 'Ѐ' and <= 'ӿ';

    private static bool HasLatinWord(string value)
    {
        var run = 0;

        foreach (var character in value)
        {
            run = char.IsAsciiLetter(character) ? run + 1 : 0;

            if (run >= 3)
            {
                return true;
            }
        }

        return false;
    }
}
