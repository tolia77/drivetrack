using System.Xml.Linq;
using DriveTrack.Integration.Tests.Support;

namespace DriveTrack.Integration.Tests.Architecture;

// The compiler drops unused references from metadata, so the declared graph is read from the project
// files; metadata then confirms no forbidden assembly was linked in anyway.
public class LayeringTests
{
    private const string Domain = "DriveTrack.Domain";
    private const string Application = "DriveTrack.Application";
    private const string Infrastructure = "DriveTrack.Infrastructure";
    private const string Web = "DriveTrack.Web";

    private static readonly string[] AllLayers = [Domain, Application, Infrastructure, Web];

    private static readonly string CompositionRoot = "Program.cs";

    private static readonly Dictionary<string, string[]> AllowedReferences = new()
    {
        [Domain] = [],
        [Application] = [Domain],
        [Infrastructure] = [Application, Domain],
        // Web needs Domain too: ICurrentUser's members are Domain identities.
        [Web] = [Application, Domain, Infrastructure],
    };

    [Theory]
    [InlineData(Domain)]
    [InlineData(Application)]
    [InlineData(Infrastructure)]
    [InlineData(Web)]
    public void Project_declares_exactly_the_references_AD1_permits(string project)
    {
        var declared = DeclaredProjectReferences(project);

        Assert.Equal(
            AllowedReferences[project].Order().ToArray(),
            declared.Order().ToArray());
    }

    [Fact]
    public void Domain_carries_no_package_reference()
    {
        var document = XDocument.Load(RepositoryLayout.ProjectFile(Domain));

        var packages = document.Descendants()
            .Where(e => e.Name.LocalName == "PackageReference")
            .Select(e => e.Attribute("Include")?.Value ?? string.Empty)
            .ToArray();

        Assert.Empty(packages);
    }

    [Theory]
    [InlineData(Domain)]
    [InlineData(Application)]
    [InlineData(Infrastructure)]
    [InlineData(Web)]
    public void Compiled_assembly_links_no_forbidden_layer(string project)
    {
        var assembly = LayerAssemblies.Resolve(project);
        var allowed = AllowedReferences[project];

        var linkedLayers = assembly.GetReferencedAssemblies()
            .Select(reference => reference.Name)
            .Where(name => name is not null && AllLayers.Contains(name))
            .Select(name => name!)
            .ToArray();

        var forbidden = linkedLayers.Except(allowed).ToArray();

        Assert.Empty(forbidden);
    }

    [Fact]
    public void Only_ProgramCs_in_Web_names_an_Infrastructure_namespace()
    {
        var webDirectory = RepositoryLayout.ProjectDirectory(Web);

        var offenders = new List<string>();

        var sources = Directory
            .EnumerateFiles(webDirectory, "*.*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                        || path.EndsWith(".razor", StringComparison.OrdinalIgnoreCase))
            .Where(path => !IsBuildOutput(path, webDirectory));

        foreach (var path in sources)
        {
            var relative = Path.GetRelativePath(webDirectory, path);

            // Only the root Program.cs is exempt, not any file of that name further down.
            if (relative.Equals(CompositionRoot, StringComparison.Ordinal))
            {
                continue;
            }

            if (File.ReadAllText(path).Contains("DriveTrack.Infrastructure", StringComparison.Ordinal))
            {
                offenders.Add(relative);
            }
        }

        Assert.Empty(offenders);
    }

    private static bool IsBuildOutput(string path, string projectDirectory)
    {
        var relative = Path.GetRelativePath(projectDirectory, path);
        var segments = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        return segments.Any(segment =>
            segment.Equals("bin", StringComparison.OrdinalIgnoreCase) ||
            segment.Equals("obj", StringComparison.OrdinalIgnoreCase));
    }

    private static string[] DeclaredProjectReferences(string project)
    {
        var document = XDocument.Load(RepositoryLayout.ProjectFile(project));

        return document.Descendants()
            .Where(element => element.Name.LocalName == "ProjectReference")
            .Select(element => element.Attribute("Include")?.Value ?? string.Empty)
            .Select(include => Path.GetFileNameWithoutExtension(include.Replace('\\', '/')))
            .Where(name => !string.IsNullOrEmpty(name))
            .Distinct()
            .ToArray();
    }
}
