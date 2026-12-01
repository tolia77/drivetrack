using System.Text.RegularExpressions;
using DriveTrack.Integration.Tests.Support;

namespace DriveTrack.Integration.Tests.Architecture;

// Chat must stay deletable: only the module and its explicitly listed seams may name it.
public class SeverabilityTests
{
    // The entity is matched by namespace, not the bare word "Message", which the framework uses everywhere.
    private static readonly string[] ChatNames =
    [
        "DriveTrack.Domain.Chat",
        "DriveTrack.Application.Chat",
        "IChatService",
        "ChatService",
        "ChatHub",

        // Watched by name: IUnitOfWork and UnitOfWork hold it without naming chat's namespaces.
        "IMessageRepository",

        "ChatViews",

        "ChatMessageView",
        "ChatThreadView",
        "ChatThreadSummaryView",
        "ChatLine",

        "ChatRosterRow",
        "ChatDaySeparator",
    ];

    private static readonly string[] AllowedSeams =
    [
        Path.Combine("DriveTrack.Domain", "Chat", "Message.cs"),
        Path.Combine("DriveTrack.Application", "Chat", "ChatMessage.cs"),
        Path.Combine("DriveTrack.Application", "Chat", "ChatService.cs"),
        Path.Combine("DriveTrack.Application", "Chat", "ChatThread.cs"),
        Path.Combine("DriveTrack.Application", "Chat", "ChatThreadSummary.cs"),
        Path.Combine("DriveTrack.Application", "Chat", "IChatService.cs"),
        Path.Combine("DriveTrack.Application", "Chat", "SendMessageCommand.cs"),
        Path.Combine("DriveTrack.Application", "Chat", "SendMessageCommandValidator.cs"),
        Path.Combine("DriveTrack.Application", "Abstractions", "Persistence", "IMessageRepository.cs"),
        Path.Combine("DriveTrack.Application", "Abstractions", "Persistence", "IUnitOfWork.cs"),

        Path.Combine("DriveTrack.Application", "Dashboard", "DashboardService.cs"),
        Path.Combine("DriveTrack.Infrastructure", "DependencyInjection.cs"),
        Path.Combine("DriveTrack.Infrastructure", "Persistence", "AppDbContext.cs"),
        Path.Combine("DriveTrack.Infrastructure", "Persistence", "UnitOfWork.cs"),
        Path.Combine("DriveTrack.Infrastructure", "Persistence", "Configurations", "MessageConfiguration.cs"),
        Path.Combine("DriveTrack.Infrastructure", "Persistence", "Repositories", "EfMessageRepository.cs"),
        Path.Combine("DriveTrack.Web", "Authentication", "HubCaller.cs"),
        Path.Combine("DriveTrack.Web", "Components", "Pages", "Chat", "ChatPage.razor"),
        Path.Combine("DriveTrack.Web", "Components", "Pages", "Chat", "ChatLine.razor"),
        Path.Combine("DriveTrack.Web", "Components", "Pages", "Chat", "ChatRosterRow.razor"),
        Path.Combine("DriveTrack.Web", "Components", "Pages", "Chat", "ChatDaySeparator.razor"),
        Path.Combine("DriveTrack.Web", "Components", "Pages", "Chat", "ChatViews.cs"),
        Path.Combine("DriveTrack.Web", "Hubs", "ChatHub.cs"),
        Path.Combine("DriveTrack.Web", "Program.cs"),
    ];

    // Generated from the model, so it names every entity.
    private static readonly string MigrationsFolder =
        Path.Combine("DriveTrack.Infrastructure", "Persistence", "Migrations") + Path.DirectorySeparatorChar;

    [Fact]
    public void There_are_sources_to_scan()
    {
        // An empty file set would make every assertion below vacuously true.
        Assert.NotEmpty(Sources());
    }

    [Fact]
    public void No_file_outside_the_chat_module_and_its_seams_names_chat()
    {
        var offenders = Sources()
            .Where(path => !IsSeam(path))
            .Where(path => ChatNames.Any(name =>
                File.ReadAllText(path).Contains(name, StringComparison.Ordinal)))
            .Select(Relative)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Empty(offenders);
    }

    [Fact]
    public void Every_named_seam_still_exists_and_still_names_chat()
    {
        var source = RepositoryLayout.Source.FullName;

        var stale = AllowedSeams
            .Where(seam =>
            {
                var path = Path.Combine(source, seam);

                return !File.Exists(path)
                    || !ChatNames.Any(name =>
                        File.ReadAllText(path).Contains(name, StringComparison.Ordinal));
            })
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Empty(stale);
    }

    [Fact]
    public void No_entity_holds_a_navigation_back_into_the_conversation()
    {
        // A name scan cannot see a navigation inside Domain. WithMany() with no navigation keeps the
        // foreign key one-directional.
        var configuration = File.ReadAllText(Path.Combine(
            RepositoryLayout.ProjectDirectory("DriveTrack.Infrastructure"),
            "Persistence",
            "Configurations",
            "MessageConfiguration.cs"));

        Assert.Contains(".WithMany()", configuration, StringComparison.Ordinal);

        // Comments stripped: Driver.cs explains the rule in prose.
        var driver = WithoutComments(File.ReadAllText(Path.Combine(
            RepositoryLayout.ProjectDirectory("DriveTrack.Domain"), "Drivers", "Driver.cs")));

        Assert.DoesNotContain("Message", driver, StringComparison.Ordinal);
    }

    private static string WithoutComments(string source)
    {
        source = Regex.Replace(
            source, @"/\*.*?\*/", " ", RegexOptions.Singleline, TimeSpan.FromSeconds(5));

        return Regex.Replace(
            source, @"//[^\r\n]*", " ", RegexOptions.None, TimeSpan.FromSeconds(5));
    }

    private static string[] Sources() =>
    [
        .. Directory
            .EnumerateFiles(RepositoryLayout.Source.FullName, "*.*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                        || path.EndsWith(".razor", StringComparison.OrdinalIgnoreCase))
            .Where(path => !IsBuildOutput(path))
            .Order(StringComparer.Ordinal),
    ];

    private static bool IsSeam(string path)
    {
        var relative = Relative(path);

        return relative.StartsWith(MigrationsFolder, StringComparison.Ordinal)
            || AllowedSeams.Contains(relative, StringComparer.Ordinal);
    }

    private static string Relative(string path) =>
        Path.GetRelativePath(RepositoryLayout.Source.FullName, path);

    private static bool IsBuildOutput(string path)
    {
        var relative = Relative(path);

        return relative.Contains(
                   Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar,
                   StringComparison.Ordinal)
            || relative.Contains(
                   Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar,
                   StringComparison.Ordinal);
    }
}
