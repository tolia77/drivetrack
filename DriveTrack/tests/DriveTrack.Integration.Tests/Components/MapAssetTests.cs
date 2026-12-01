using System.Net;
using System.Text.RegularExpressions;
using DriveTrack.Integration.Tests.Persistence;
using DriveTrack.Integration.Tests.Support;

namespace DriveTrack.Integration.Tests.Components;

public class MapAssetTests
{
    private static string LeafletDirectory { get; } = Path.Combine(
        RepositoryLayout.ProjectDirectory("DriveTrack.Web"), "wwwroot", "lib", "leaflet");

    [Theory]
    [InlineData("leaflet-src.esm.js")]
    [InlineData("leaflet.css")]
    [InlineData("images/layers.png")]
    [InlineData("images/layers-2x.png")]
    [InlineData("images/marker-icon.png")]
    [InlineData("images/marker-icon-2x.png")]
    [InlineData("images/marker-shadow.png")]
    public void The_vendored_asset_is_on_disk(string relativePath)
    {
        var file = new FileInfo(Path.Combine(LeafletDirectory, relativePath.Replace('/', Path.DirectorySeparatorChar)));

        Assert.True(file.Exists, $"Leaflet asset '{relativePath}' is missing from wwwroot/lib/leaflet/.");
        Assert.True(file.Length > 0, $"Leaflet asset '{relativePath}' is empty.");
    }

    [Fact]
    public void The_shipped_library_is_the_pinned_version()
    {
        var bundle = File.ReadAllText(Path.Combine(LeafletDirectory, "leaflet-src.esm.js"));

        var banner = Regex.Match(
            bundle,
            @"Leaflet (?<version>\d+\.\d+\.\d+)",
            RegexOptions.None,
            TimeSpan.FromSeconds(5));

        Assert.True(banner.Success, "The vendored Leaflet bundle carries no version banner.");
        Assert.Equal("1.9.4", banner.Groups["version"].Value);

        // The source map reference is stripped: it points at a file that is not shipped.
        Assert.DoesNotContain("sourceMappingURL", bundle, StringComparison.Ordinal);
    }

    [Fact]
    public void The_module_loads_the_vendored_copy_and_never_a_cdn()
    {
        var module = SharedMarkup.ReadShared("DtMap.razor.js");

        Assert.Contains(@"""/lib/leaflet/leaflet-src.esm.js""", module, StringComparison.Ordinal);
        Assert.Contains(@"""/lib/leaflet/leaflet.css""", module, StringComparison.Ordinal);
        Assert.Contains(@"""/lib/leaflet/images/""", module, StringComparison.Ordinal);

        foreach (var host in new[] { "unpkg.com", "cdnjs", "jsdelivr", "cdn.leafletjs", "leafletjs.com" })
        {
            Assert.DoesNotContain(host, module, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void The_stylesheet_is_injected_at_run_time_so_the_shell_keeps_two_links()
    {
        // App.razor is pinned to two stylesheets, and bundling leaflet.css into app.scss would break
        // its relative url(images/...), so the module injects it.
        var module = SharedMarkup.ReadShared("DtMap.razor.js");
        var shell = SharedMarkup.ReadComponent("App.razor");

        Assert.Contains("document.head.appendChild(link)", module, StringComparison.Ordinal);
        Assert.Contains("document.getElementById(stylesheetId)", module, StringComparison.Ordinal);
        Assert.DoesNotContain("leaflet", shell, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("Shared/DesignSystem/DtDialog.razor", "Components/Shared/DesignSystem/DtDialog.razor.js")]
    [InlineData("Shared/DesignSystem/DtFailureBanner.razor", "Components/Shared/DesignSystem/DtFailureBanner.razor.js")]
    [InlineData("Shared/DesignSystem/DtMap.razor", "Components/Shared/DesignSystem/DtMap.razor.js")]
    [InlineData("Shared/DesignSystem/DtSignaturePad.razor", "Components/Shared/DesignSystem/DtSignaturePad.razor.js")]
    [InlineData("Pages/Deliveries/Proof/ProofCapture.razor", "Components/Pages/Deliveries/Proof/ProofCapture.razor.js")]
    public void The_component_imports_the_module_at_the_path_that_is_served(string component, string served)
    {
        var source = SharedMarkup.ReadComponent(component.Split('/'));

        Assert.Contains($"private const string ModulePath = \"./{served}\";", source, StringComparison.Ordinal);
    }

    [Fact]
    public void The_vendored_stylesheet_keeps_its_own_image_paths()
    {
        // Beside the images, so Leaflet's relative url(images/...) resolves.
        var stylesheet = File.ReadAllText(Path.Combine(LeafletDirectory, "leaflet.css"));

        Assert.Contains("images/", stylesheet, StringComparison.Ordinal);
        Assert.Contains(".leaflet-container", stylesheet, StringComparison.Ordinal);
    }
}

public class MapAssetDeliveryTests(PostgresFixture postgres)
{
    [Theory]
    [InlineData("lib/leaflet/leaflet.css")]
    [InlineData("lib/leaflet/leaflet-src.esm.js")]
    [InlineData("lib/leaflet/images/marker-icon.png")]
    [InlineData("Components/Shared/DesignSystem/DtDialog.razor.js")]
    [InlineData("Components/Shared/DesignSystem/DtFailureBanner.razor.js")]
    [InlineData("Components/Shared/DesignSystem/DtMap.razor.js")]
    [InlineData("Components/Shared/DesignSystem/DtSignaturePad.razor.js")]
    [InlineData("Components/Pages/Deliveries/Proof/ProofCapture.razor.js")]
    public async Task The_vendored_asset_is_served(string path)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = await ApiFactory.CreateAsync(postgres.ConnectionString, cancellationToken);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var content = await response.Content.ReadAsByteArrayAsync(cancellationToken);

        Assert.NotEmpty(content);
    }
}
