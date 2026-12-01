using System.Reflection;
using System.Text.RegularExpressions;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Locations;
using DriveTrack.Application.Deliveries;
using DriveTrack.Application.Deliveries.Proof;
using DriveTrack.Integration.Tests.Support;
using DriveTrack.Web.Components.Pages.Deliveries.Proof;
using DriveTrack.Web.Components.Shared.Screens;
using Microsoft.Extensions.DependencyInjection;

namespace DriveTrack.Integration.Tests.Components;

public class CircuitCancellationTests
{
    // Every circuit-rendered component that passes a CancellationToken to a capability. Exempt:
    // ChatPage (works through IJSRuntime, no capability) and the statically rendered SignIn/Register
    // pages (they use HttpContext.RequestAborted).
    private static readonly string[] ExpectedScreens =
    [
        "DriveTrack.Web.Components.Pages.Accounts.ProfilePage",
        "DriveTrack.Web.Components.Layout.NavMenu",
        "DriveTrack.Web.Components.Pages.Admin.ClientsPage",
        "DriveTrack.Web.Components.Pages.Admin.DispatchersPage",
        "DriveTrack.Web.Components.Pages.Admin.NotificationsPage",
        "DriveTrack.Web.Components.Pages.Dashboard.DashboardPage",
        "DriveTrack.Web.Components.Pages.Deliveries.DeliveriesPage",
        "DriveTrack.Web.Components.Pages.Deliveries.DeliveryDetailsPage",
        "DriveTrack.Web.Components.Pages.Deliveries.DeliveryFormDialog",
        "DriveTrack.Web.Components.Pages.Deliveries.DeliveryTimeline",
        "DriveTrack.Web.Components.Pages.Drivers.DriversPage",
        "DriveTrack.Web.Components.Pages.HomePage",
        "DriveTrack.Web.Components.Pages.Deliveries.MyDeliveriesPage",
        "DriveTrack.Web.Components.Pages.Shifts.MyShiftsPage",
        "DriveTrack.Web.Components.Pages.Deliveries.Proof.ProofCapture",
        "DriveTrack.Web.Components.Pages.Deliveries.Proof.ProofView",
        "DriveTrack.Web.Components.Pages.Reviews.ReviewsPage",
        "DriveTrack.Web.Components.Pages.Shifts.ShiftsPage",
        "DriveTrack.Web.Components.Pages.Vehicles.VehiclesPage",
        "DriveTrack.Web.Components.Shared.DesignSystem.DtLocationPicker",
    ];

    // Paths relative to Components/, forward-slashed.
    private static readonly string[] StaticallyRenderedForms =
    [
        "Pages/Accounts/RegisterPage.razor",
        "Pages/Accounts/SignInPage.razor",
    ];

    private static string ComponentsDirectory { get; } = Path.Combine(
        RepositoryLayout.ProjectDirectory("DriveTrack.Web"), "Components");

    [Fact]
    public void Every_interactive_screen_scopes_its_work_to_the_circuit()
    {
        var actual = Screens()
            .Select(screen => screen.FullName!)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(
            ExpectedScreens.OrderBy(name => name, StringComparer.Ordinal).ToArray(),
            actual);
    }

    [Fact]
    public void Nothing_in_the_web_assembly_but_the_base_owns_a_cancellation_source()
    {
        // The whole assembly, not just the screens: a helper or layout outside the hierarchy is the
        // likelier regression.
        var offenders = typeof(CircuitScopedComponent).Assembly
            .GetTypes()
            .Where(type => type != typeof(CircuitScopedComponent))
            .SelectMany(type => type.GetFields(
                BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
            .Where(field => field.FieldType == typeof(CancellationTokenSource))
            .Select(field => $"{field.DeclaringType!.FullName}.{field.Name}")
            .ToArray();

        Assert.True(
            offenders.Length == 0,
            "DriveTrack.Web declares a CancellationTokenSource outside CircuitScopedComponent: "
                + string.Join(", ", offenders));
    }

    [Fact]
    public void Every_screen_that_scopes_work_to_a_token_derives_from_the_base()
    {
        // Reflection cannot see a screen that never joined the hierarchy, so this reads the source.
        var offenders = new List<string>();
        var exemptionsSeen = new List<string>();

        foreach (var file in ScreenSources())
        {
            var source = WithoutComments(File.ReadAllText(file));
            var relative = Path.GetRelativePath(ComponentsDirectory, file).Replace('\\', '/');

            if (!Regex.IsMatch(
                    source,
                    @"\bCancellationToken\b|\bRequestAborted\b|\bCircuitToken\b",
                    RegexOptions.None,
                    TimeSpan.FromSeconds(5)))
            {
                continue;
            }

            if (StaticallyRenderedForms.Contains(relative, StringComparer.Ordinal))
            {
                exemptionsSeen.Add(relative);

                continue;
            }

            if (source.Contains("@inherits CircuitScopedComponent", StringComparison.Ordinal)
                || (source.Contains("@inherits PagedScreen<", StringComparison.Ordinal)
                    && typeof(CircuitScopedComponent).IsAssignableFrom(typeof(PagedScreen<,,>))))
            {
                continue;
            }

            offenders.Add(relative);
        }

        Assert.True(
            offenders.Count == 0,
            "A screen under Components/ hands out a cancellation token without deriving from "
                + "CircuitScopedComponent: " + string.Join(", ", offenders));

        // Exemptions must still match real files, or a stale one would excuse a screen nobody meant to.
        Assert.Equal(
            StaticallyRenderedForms.OrderBy(name => name, StringComparer.Ordinal).ToArray(),
            exemptionsSeen.OrderBy(name => name, StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void No_screen_hands_a_capability_an_uncancellable_token()
    {
        // Catches a screen that derives from the base but still passes CancellationToken.None.
        var offenders = new List<string>();

        foreach (var file in ScreenSources())
        {
            var lines = WithoutComments(File.ReadAllText(file)).Split('\n');

            for (var index = 0; index < lines.Length; index++)
            {
                // default in an argument position is the same uncancellable token.
                if (!Regex.IsMatch(
                        lines[index],
                        @"\bCancellationToken\s*\.\s*None\b|(?<=[(,]\s{0,40})default\s*[,)]",
                        RegexOptions.None,
                        TimeSpan.FromSeconds(5)))
                {
                    continue;
                }

                offenders.Add($"{Path.GetRelativePath(ComponentsDirectory, file).Replace('\\', '/')}:{index + 1}");
            }
        }

        Assert.True(
            offenders.Count == 0,
            "A screen under Components/ passes an uncancellable token where its own CircuitToken "
                + "belongs: " + string.Join(", ", offenders));
    }

    [Theory]
    [MemberData(nameof(ScreenNames))]
    public async Task A_disposed_screen_leaves_a_cancelled_token_that_can_still_be_read(string screenName)
    {
        var screen = (CircuitScopedComponent)Activator.CreateInstance(Screen(screenName))!;

        Assert.False(screen.CircuitToken.IsCancellationRequested);

        await DisposeAsRendererWouldAsync(screen);

        var token = screen.CircuitToken;

        Assert.True(token.IsCancellationRequested);

        Assert.True(screen.CircuitToken.IsCancellationRequested);
        Assert.True(screen.CircuitToken.CanBeCanceled);

        // IsCancellationRequested is readable even on a disposed source; Register and WaitHandle are
        // the members that throw ObjectDisposedException.
        var registered = false;

        using (token.Register(() => registered = true))
        {
            // Registering on a cancelled token runs the callback immediately.
            Assert.True(registered);
        }

        Assert.NotNull(token.WaitHandle);
        Assert.True(token.WaitHandle.WaitOne(0));
    }

    [Fact]
    public async Task The_capture_panel_is_cancelled_even_though_it_is_disposed_asynchronously()
    {
        // The renderer disposes ProofCapture via IAsyncDisposable only, so DisposeAsync must cancel
        // the base itself.
        var panel = new Web.Components.Pages.Deliveries.Proof.ProofCapture();

        Assert.False(panel.CircuitToken.IsCancellationRequested);

        await panel.DisposeAsync();

        Assert.True(panel.CircuitToken.IsCancellationRequested);
    }

    [Fact]
    public async Task A_proof_read_cancelled_mid_flight_does_not_escape_the_renderer()
    {
        var html = await ComponentRenderer.RenderAsync<Web.Components.Pages.Deliveries.Proof.ProofView>(
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["DeliveryId"] = 1,
            },
            services => services.AddSingleton<IProofOfDeliveryService>(new CancellingProofService()));

        Assert.DoesNotContain("alert-danger", html, StringComparison.Ordinal);

        Assert.DoesNotContain("dt-proof-facts", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_screen_hands_its_capability_the_token_its_teardown_cancels()
    {
        // Proves the token actually handed to the capability is the one teardown cancels.
        var capability = new RecordingProofService();

        await ComponentRenderer.RenderAsync<Web.Components.Pages.Deliveries.Proof.ProofView>(
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["DeliveryId"] = 1,
            },
            services => services.AddSingleton<IProofOfDeliveryService>(capability));

        var handed = Assert.Single(capability.Handed);

        // False for both CancellationToken.None and default.
        Assert.True(handed.CanBeCanceled);

        // ComponentRenderer disposes the renderer (and so the screen) before returning.
        Assert.True(handed.IsCancellationRequested);
    }

    [Fact]
    public async Task A_capture_cancelled_by_closing_the_panel_is_not_reported()
    {
        // Static rendering cannot press Submit, so the catch filter's rule is asserted directly.
        var panel = new Web.Components.Pages.Deliveries.Proof.ProofCapture();

        await panel.DisposeAsync();

        Assert.False(panel.Reports(new OperationCanceledException()));

        // TaskCanceledException derives from OperationCanceledException; the rule must cover it.
        Assert.False(panel.Reports(new TaskCanceledException()));
    }

    [Fact]
    public void A_capture_that_really_failed_is_still_reported()
    {
        var panel = new Web.Components.Pages.Deliveries.Proof.ProofCapture();

        Assert.True(panel.Reports(new InvalidOperationException("The object store is not configured.")));

        // A cancellation that is not this screen's (e.g. an outbound timeout) is a real failure.
        Assert.True(panel.Reports(new OperationCanceledException()));
    }

    [Fact]
    public void No_blanket_catch_in_the_component_tree_reports_a_cancellation()
    {
        var offenders = new List<string>();

        foreach (var file in Directory.EnumerateFiles(ComponentsDirectory, "*.*", SearchOption.AllDirectories)
                     .Where(path => path.EndsWith(".razor", StringComparison.OrdinalIgnoreCase)
                         || path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                     .OrderBy(path => path, StringComparer.Ordinal))
        {
            // Comments stripped (line structure kept): prose about catch clauses is not a breach.
            var lines = WithoutComments(File.ReadAllText(file)).Split('\n');

            for (var index = 0; index < lines.Length; index++)
            {
                var line = lines[index];

                // Bare catch is matched as "catch not followed by (": braces open on the next line,
                // so "catch {" never appears.
                if (!Regex.IsMatch(
                        line,
                        @"\bcatch\b(?!\s*\()|\bcatch\s*\(\s*(System\.)?Exception\b",
                        RegexOptions.None,
                        TimeSpan.FromSeconds(5)))
                {
                    continue;
                }

                // Exempt only with the shared Reports filter, the right way up, on the same line.
                if (Regex.IsMatch(
                        line,
                        @"when\s*\(\s*Reports\s*\(",
                        RegexOptions.None,
                        TimeSpan.FromSeconds(5)))
                {
                    continue;
                }

                offenders.Add($"{Path.GetRelativePath(ComponentsDirectory, file)}:{index + 1}");
            }
        }

        // A catch whose when-clause is on the next line fails here by design: keep it on one line.
        Assert.True(
            offenders.Count == 0,
            "A catch under Components/ swallows everything without carrying `when (Reports(...))` "
                + "on the same line: " + string.Join(", ", offenders));
    }

    // Strips //, /* */ and @* *@ comments, keeping line breaks. Not quote-aware: "http://x" is cut too.
    private static string WithoutComments(string source)
    {
        source = Regex.Replace(
            source, @"@\*.*?\*@", Blank, RegexOptions.Singleline, TimeSpan.FromSeconds(5));

        source = Regex.Replace(
            source, @"/\*.*?\*/", Blank, RegexOptions.Singleline, TimeSpan.FromSeconds(5));

        return Regex.Replace(
            source, @"//[^\r\n]*", " ", RegexOptions.None, TimeSpan.FromSeconds(5));

        static string Blank(Match comment) =>
            new('\n', comment.Value.Count(character => character == '\n'));
    }

    public static TheoryData<string> ScreenNames()
    {
        var data = new TheoryData<string>();

        foreach (var name in ExpectedScreens)
        {
            data.Add(name);
        }

        return data;
    }

    private static IEnumerable<string> ScreenSources() =>
        Directory.EnumerateFiles(ComponentsDirectory, "*.razor", SearchOption.AllDirectories)
            .OrderBy(path => path, StringComparer.Ordinal);

    private static IEnumerable<Type> Screens() =>
        typeof(CircuitScopedComponent).Assembly
            .GetTypes()
            .Where(type => !type.IsAbstract && typeof(CircuitScopedComponent).IsAssignableFrom(type));

    private static Type Screen(string name) =>
        typeof(CircuitScopedComponent).Assembly.GetType(name, throwOnError: true)!;

    // A component that is IAsyncDisposable is disposed only that way, as the renderer does.
    private static async Task DisposeAsRendererWouldAsync(CircuitScopedComponent screen)
    {
        if (screen is IAsyncDisposable asynchronous)
        {
            await asynchronous.DisposeAsync();

            return;
        }

        screen.Dispose();
    }

    private sealed class CancellingProofService : IProofOfDeliveryService
    {
        public Task<ProofOfDeliveryView> CaptureAsync(
            int deliveryId,
            CaptureProofCommand command,
            CancellationToken cancellationToken) =>
            throw new OperationCanceledException();

        public Task<ProofOfDeliveryView> GetAsync(int deliveryId, CancellationToken cancellationToken) =>
            throw new OperationCanceledException();

        public Task<ProofAssetContent> OpenAssetAsync(int assetId, CancellationToken cancellationToken) =>
            throw new OperationCanceledException();
    }

    private sealed class RecordingProofService : IProofOfDeliveryService
    {
        private readonly List<CancellationToken> _handed = [];

        public IReadOnlyList<CancellationToken> Handed => _handed;

        public Task<ProofOfDeliveryView> CaptureAsync(
            int deliveryId,
            CaptureProofCommand command,
            CancellationToken cancellationToken) =>
            Record(cancellationToken);

        public Task<ProofOfDeliveryView> GetAsync(int deliveryId, CancellationToken cancellationToken) =>
            Record(cancellationToken);

        public Task<ProofAssetContent> OpenAssetAsync(int assetId, CancellationToken cancellationToken)
        {
            _handed.Add(cancellationToken);

            return Task.FromResult(new ProofAssetContent("image/png", Stream.Null));
        }

        private Task<ProofOfDeliveryView> Record(CancellationToken cancellationToken)
        {
            _handed.Add(cancellationToken);

            return Task.FromResult(new ProofOfDeliveryView(
                1,
                "Олена Петренко",
                new LocationView(new MapLocation(50.4501, 30.5234), null),
                new DateTimeOffset(2026, 9, 7, 12, 0, 0, TimeSpan.Zero),
                null,
                []));
        }
    }
}
