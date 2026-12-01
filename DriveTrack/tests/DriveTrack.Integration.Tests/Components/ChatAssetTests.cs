using System.Net;
using System.Text.RegularExpressions;
using DriveTrack.Integration.Tests.Persistence;
using DriveTrack.Integration.Tests.Support;

namespace DriveTrack.Integration.Tests.Components;

// No CDN: the vendored client must work on a network the customer controls.
public class ChatAssetTests
{
    private const string PinnedVersion = "10.0.11";

    private static string SignalRDirectory { get; } = Path.Combine(
        RepositoryLayout.ProjectDirectory("DriveTrack.Web"), "wwwroot", "lib", "signalr");

    private static string ChatModulePath { get; } = Path.Combine(
        RepositoryLayout.ProjectDirectory("DriveTrack.Web"),
        "Components", "Pages", "Chat", "ChatPage.razor.js");

    [Fact]
    public void The_vendored_client_is_on_disk_and_is_not_empty()
    {
        var file = new FileInfo(Path.Combine(SignalRDirectory, "signalr.js"));

        Assert.True(file.Exists, "The SignalR client is missing from wwwroot/lib/signalr/.");
        Assert.True(file.Length > 0, "The vendored SignalR client is empty.");
    }

    [Fact]
    public void The_shipped_client_is_the_pinned_version()
    {
        var bundle = File.ReadAllText(Path.Combine(SignalRDirectory, "signalr.js"));

        // The bundle's own version is what the client sends on the negotiate handshake.
        var banner = Regex.Match(
            bundle,
            @"VERSION\s*=\s*'(?<version>\d+\.\d+\.\d+)'",
            RegexOptions.None,
            TimeSpan.FromSeconds(5));

        Assert.True(banner.Success, "The vendored SignalR bundle carries no version constant.");
        Assert.Equal(PinnedVersion, banner.Groups["version"].Value);

        // Vendored verbatim except for the source map reference: shipping a sourceMappingURL for a
        // file that is not there produces a 404 in every developer's console.
        Assert.DoesNotContain("sourceMappingURL", bundle, StringComparison.Ordinal);
    }

    [Fact]
    public void The_client_major_version_matches_the_server_it_talks_to()
    {
        // A browser client and a hub of different majors negotiate a protocol one of them does not
        // implement, and the symptom is a connection that opens and then closes with no message.
        var bundle = File.ReadAllText(Path.Combine(SignalRDirectory, "signalr.js"));

        Assert.Contains("VERSION = '10.", bundle, StringComparison.Ordinal);

        // The server comes from the shared framework; the SignalR package here is the client, referenced by
        // this test project alone.
        var props = File.ReadAllText(
            Path.Combine(RepositoryLayout.SolutionRoot.FullName, "Directory.Build.props"));

        Assert.Contains("<TargetFramework>net10.0</TargetFramework>", props, StringComparison.Ordinal);

        Assert.DoesNotContain(
            "Microsoft.AspNetCore.SignalR",
            File.ReadAllText(RepositoryLayout.ProjectFile("DriveTrack.Web")),
            StringComparison.Ordinal);
    }

    [Fact]
    public void The_module_loads_the_vendored_copy_and_never_a_cdn()
    {
        var module = File.ReadAllText(ChatModulePath);

        Assert.Contains(@"""/lib/signalr/signalr.js""", module, StringComparison.Ordinal);
        Assert.Contains(@"""/hubs/chat""", module, StringComparison.Ordinal);

        foreach (var host in new[] { "unpkg.com", "cdnjs", "jsdelivr", "microsoft.com", "http://", "https://" })
        {
            Assert.DoesNotContain(host, module, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void The_client_is_injected_at_run_time_so_the_shell_keeps_its_one_script()
    {
        // The UMD bundle assigns window.signalR, so it is injected as a classic script on first use rather
        // than linked from App.razor for every page.
        var module = File.ReadAllText(ChatModulePath);
        var shell = SharedMarkup.ReadComponent("App.razor");

        Assert.Contains("document.head.appendChild(script)", module, StringComparison.Ordinal);
        Assert.Contains("window.signalR", module, StringComparison.Ordinal);
        Assert.DoesNotContain("signalr", shell, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void The_screen_imports_the_module_at_the_path_that_is_served()
    {
        // The served route and the string the component hands to import() have to be the same path.
        // They are written in two files and nothing else compares them.
        var screen = SharedMarkup.ReadComponent("Pages", "Chat", "ChatPage.razor");

        Assert.Contains(
            "private const string ModulePath = \"./Components/Pages/Chat/ChatPage.razor.js\";",
            screen,
            StringComparison.Ordinal);
    }

    [Fact]
    public void The_newest_line_is_scrolled_to_after_a_join_and_after_every_arrival()
    {
        var module = File.ReadAllText(ChatModulePath);

        Assert.Contains("export function scrollToNewest(elementId)", module, StringComparison.Ordinal);

        Assert.Contains("list.scrollTop = list.scrollHeight;", module, StringComparison.Ordinal);

        // Guarded, because the list is gone the moment the caller navigates away and an unguarded
        // read would throw inside the interop call rather than do nothing.
        Assert.Contains("document.getElementById(elementId)", module, StringComparison.Ordinal);

        var screen = SharedMarkup.ReadComponent("Pages", "Chat", "ChatPage.razor");

        Assert.Contains(@"InvokeVoidAsync(""scrollToNewest"", _listId)", screen, StringComparison.Ordinal);
        Assert.Equal(2, SharedMarkup.Occurrences(screen, "await ScrollAsync();"));

        Assert.Contains(@"<ol id=""@_listId""", screen, StringComparison.Ordinal);
    }

    [Fact]
    public void A_reconnected_connection_rejoins_the_conversation_it_was_in()
    {
        // Group membership is per connection id and a reconnect gets a new one, so the module must rejoin.
        var module = File.ReadAllText(ChatModulePath);

        Assert.Contains("withAutomaticReconnect()", module, StringComparison.Ordinal);
        Assert.Contains("connection.onreconnected(", module, StringComparison.Ordinal);
        Assert.Contains(@"connection.invoke(""JoinThread"", handle.joined)", module, StringComparison.Ordinal);

        Assert.Contains("handle.joined = driverId;", module, StringComparison.Ordinal);
        Assert.Contains("handle.joined = null;", module, StringComparison.Ordinal);

        // The rejoin's history is replayed, or messages sent during the outage are missing.
        Assert.Contains(
            @"dotNetRef.invokeMethodAsync(""ReceiveMessageAsync"", thread.driverId, message)",
            module,
            StringComparison.Ordinal);

        // Replayed through the same callback a broadcast arrives on, which is only safe because
        // that callback drops a line it is already showing.
        var screen = SharedMarkup.ReadComponent("Pages", "Chat", "ChatPage.razor");

        Assert.Contains(
            "_thread.Messages.Any(line => line.Id == message.Id)",
            screen,
            StringComparison.Ordinal);
    }

    [Fact]
    public void The_screen_is_told_when_the_hub_drops_and_when_it_comes_back()
    {
        var module = File.ReadAllText(ChatModulePath);

        // `onreconnecting` is a drop the client expects to recover from; `onclose` is the retry giving up.
        Assert.Contains("connection.onreconnecting(", module, StringComparison.Ordinal);
        Assert.Contains("connection.onclose(", module, StringComparison.Ordinal);

        Assert.Contains(
            @"""ConnectionChangedAsync"", false, true", module, StringComparison.Ordinal);

        Assert.Contains(
            @"""ConnectionChangedAsync"", false, false", module, StringComparison.Ordinal);

        Assert.Contains(
            @"invokeMethodAsync(""ConnectionChangedAsync"", true, true)",
            module,
            StringComparison.Ordinal);
    }

    [Fact]
    public void A_deliberate_stop_is_not_reported_back_as_an_outage_and_never_skips_the_rejoin()
    {
        // `stop()` fires `onclose`, so a deliberate stop must not be reported as a lost connection.
        var module = File.ReadAllText(ChatModulePath);

        Assert.Contains("closing: false", module, StringComparison.Ordinal);
        Assert.Contains("handle.closing = true;", module, StringComparison.Ordinal);
        Assert.Contains("if (handle.closing) {", module, StringComparison.Ordinal);

        // The flag is raised before the stop, not after: `stop()` reaches `onclose` too quickly for
        // a flag set afterwards to have been read.
        var raised = module.IndexOf("handle.closing = true;", StringComparison.Ordinal);
        var stopped = module.IndexOf("connection.stop()", StringComparison.Ordinal);

        Assert.True(raised >= 0 && stopped >= 0);
        Assert.True(raised < stopped, "The stop is asked for before it is marked as deliberate.");

        var told = module.IndexOf(
            @"await dotNetRef.invokeMethodAsync(""ConnectionChangedAsync"", true, true);",
            StringComparison.Ordinal);

        var guarded = module.IndexOf("} catch {", StringComparison.Ordinal);
        var rejoined = module.IndexOf(
            @"connection.invoke(""JoinThread"", handle.joined)", StringComparison.Ordinal);

        Assert.True(told >= 0, "The module never tells the screen the hub came back.");
        Assert.True(
            guarded > told && guarded < rejoined,
            "A rejected interop call on reconnect skips the rejoin the reconnect exists for.");
    }

    [Fact]
    public void An_arriving_message_scrolls_only_a_reader_who_was_already_at_the_bottom()
    {
        // Only a reader already at the bottom is scrolled to the newest line.
        var module = File.ReadAllText(ChatModulePath);

        Assert.Contains("export function isAtBottom(elementId)", module, StringComparison.Ordinal);

        // Asked before the append, so the answer is about where the reader was rather than where
        // the new line left them - after it, the list is always taller than it was and the answer is
        // always "no".
        var screen = SharedMarkup.ReadComponent("Pages", "Chat", "ChatPage.razor");

        var asked = screen.IndexOf("await IsAtBottomAsync();", StringComparison.Ordinal);
        var appended = screen.IndexOf("_thread with", StringComparison.Ordinal);

        Assert.True(asked >= 0, "ChatPage.razor never asks where the reader is before appending a line.");
        Assert.True(
            asked < appended,
            "ChatPage.razor asks where the reader is after appending the line, so the answer is always "
                + "the bottom it just moved.");
    }

    [Fact]
    public void A_failed_library_fetch_is_not_remembered_forever()
    {
        // The module-scope promise must be reset on failure, or one dropped fetch kills chat for the page.
        var module = File.ReadAllText(ChatModulePath);

        // Three: the declaration at module scope, and one reset on each of the two failure paths -
        // the fetch that never arrived, and the script that arrived and defined nothing.
        Assert.Equal(3, SharedMarkup.Occurrences(module, "loading = null;"));
        Assert.Contains("script.onerror", module, StringComparison.Ordinal);

        // A script that loaded but defined no global is a failure, not a success resolving with undefined.
        Assert.Contains("if (window.signalR) {", module, StringComparison.Ordinal);
    }

    [Fact]
    public void The_hub_route_the_module_dials_is_the_one_the_host_maps()
    {
        // The hub path is written in the module and in Program.cs, and nothing else compares them.
        var module = File.ReadAllText(ChatModulePath);

        var program = File.ReadAllText(
            Path.Combine(RepositoryLayout.ProjectDirectory("DriveTrack.Web"), "Program.cs"));

        Assert.Contains(@"const hubUrl = ""/hubs/chat"";", module, StringComparison.Ordinal);
        Assert.Contains(@"MapHub<ChatHub>(""/hubs/chat""", program, StringComparison.Ordinal);

        // Outside /api, which is what lets a browser's cookie authenticate the handshake: /api
        // is bearer-only and the circuit holds no token.
        Assert.DoesNotContain("/api/hubs", program, StringComparison.Ordinal);
    }
}

// Checks the asset is served through the static web asset manifest, not merely present on disk.
public class ChatAssetDeliveryTests(PostgresFixture postgres)
{
    [Theory]
    [InlineData("lib/signalr/signalr.js")]
    [InlineData("Components/Pages/Chat/ChatPage.razor.js")]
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
