using System.Text.RegularExpressions;
using DriveTrack.Application.Accounts.Dispatchers;
using DriveTrack.Application.Authorization;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Drivers;
using DriveTrack.Integration.Tests.Support;
using DriveTrack.Web.Components.Pages.Admin;
using Microsoft.Extensions.DependencyInjection;

namespace DriveTrack.Integration.Tests.Components;

/// <summary>
/// A Blazor Server handler yields at its await and the control stays live, so a second click is a
/// second write. Asserted on source text because static renders dispatch no events: this proves
/// the guard is written, not that it is honoured at run time.
/// </summary>
public class SubmitGuardTests
{
    // The capture panel's binding is composite and already disabled before the first click, so it has
    // no C# re-entry check. Composite bindings are also why rows match "mentions the flag".
    private const string MarkupOnlyGuard = "Pages/Deliveries/Proof/ProofCapture.razor";

    // The handler is named, not just the flag: screens with several flags would otherwise pass while
    // guarding the wrong handler.
    private static readonly (string File, string Handler, string Flag, string Marker)[] Roster =
    [
        ("Pages/Chat/ChatPage.razor", "SendAsync", "_sending", "dt-chat-send"),
        (MarkupOnlyGuard, "CaptureAsync", "_saving", "dt-proof-submit"),
        ("Pages/Deliveries/DeliveryFormDialog.razor", "SaveAsync", "_saving", @"form=""delivery-form"""),
        ("Pages/Vehicles/VehiclesPage.razor", "SaveAsync", "_saving", @"form=""vehicle-form"""),
        ("Pages/Drivers/DriversPage.razor", "SaveAsync", "_saving", @"form=""driver-form"""),
        ("Pages/Accounts/ProfilePage.razor", "SaveProfileAsync", "_savingProfile", "dt-profile-save"),
        ("Pages/Accounts/ProfilePage.razor", "SavePasswordAsync", "_savingPassword", "dt-password-save"),
        ("Pages/Accounts/ProfilePage.razor", "SaveEmailAsync", "_savingEmail", "dt-email-save"),
        ("Pages/Deliveries/MyDeliveriesPage.razor", "SubmitRequestAsync", "_saving", "dt-request-submit"),
        ("Pages/Reviews/ReviewsPage.razor", "SaveAsync", "_saving", "dt-review-save"),
        ("Pages/Shifts/ShiftsPage.razor", "SaveAsync", "_saving", "dt-shift-save"),
        ("Pages/Shifts/MyShiftsPage.razor", "SaveAsync", "_saving", "dt-shift-save"),
        ("Pages/Admin/ClientsPage.razor", "SaveAsync", "_saving", "dt-client-save"),
        ("Pages/Admin/DispatchersPage.razor", "CreateAsync", "_creating", "dt-dispatcher-create"),
        ("Pages/Admin/DispatchersPage.razor", "SaveAsync", "_saving", "dt-dispatcher-save"),
        ("Pages/Deliveries/DeliveryTimeline.razor", "SubmitAsync", "_submitting", "dt-timeline-submit"),
    ];

    // Statically rendered forms and plain method="post" forms have no circuit to re-render a flag.
    // Checked rather than merely allowed, so a renamed or converted file fails.
    private static readonly string[] PostedOverHttpRatherThanACircuit =
    [
        "Pages/Accounts/RegisterPage.razor",
        "Pages/Accounts/SignInPage.razor",
        "Layout/NavMenu.razor",
        "Pages/HomePage.razor",
        "Shared/DesignSystem/DtLanguageMenu.razor",
    ];

    public static TheoryData<string, string, string, string> Controls()
    {
        var data = new TheoryData<string, string, string, string>();

        foreach (var (file, handler, flag, marker) in Roster)
        {
            data.Add(file, handler, flag, marker);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Controls))]
    public void A_submit_control_is_disabled_by_a_flag_its_handler_sets_and_always_clears(
        string file,
        string handler,
        string flag,
        string marker)
    {
        var source = SharedMarkup.ReadComponent(file.Split('/'));
        var code = WithoutComments(source);

        // No initializer: a flag born true would disable the control forever.
        Assert.Contains($"private bool {flag};", code, StringComparison.Ordinal);

        var body = HandlerBody(code, handler);

        Assert.True(body is not null, $"{file} declares no handler named {handler}.");

        // The `disabled` attribute is only a hint; the handler must also return early. An inverted
        // `if (!_saving) { return; }` would let exactly the second click through.
        var check = ReturnsEarlyOn(body!, flag);

        if (!string.Equals(file, MarkupOnlyGuard, StringComparison.Ordinal))
        {
            Assert.True(
                check >= 0,
                $"{handler} in {file} has no `if ({flag})` that returns, so a second click is not "
                    + "stopped.");
        }

        // Set before the first await, so the intermediate render already disables the control.
        var set = body!.IndexOf($"{flag} = true;", StringComparison.Ordinal);

        Assert.True(set >= 0, $"{handler} in {file} never sets {flag}.");

        // The check must precede the set, or the first click returns and the flag stays true forever.
        Assert.True(
            check < 0 || check < set,
            $"{handler} in {file} sets {flag} before it checks it, so the first click returns "
                + "without writing and leaves the control disabled for good.");

        var awaited = Regex.Match(body, @"\bawait\b", RegexOptions.None, TimeSpan.FromSeconds(5));

        Assert.True(
            !awaited.Success || set < awaited.Index,
            $"{handler} in {file} sets {flag} after its first await, so the circuit has already "
                + "yielded with the control still live.");

        // The reset must be in a `finally`, or a refused save leaves the control dead.
        Assert.True(
            FinallyBodies(body).Any(block =>
                block.Contains($"{flag} = false;", StringComparison.Ordinal)),
            $"{handler} in {file} clears {flag} outside a finally, so a refused write leaves its "
                + "control dead.");

        // Read with comments stripped, so a comment naming the class cannot stand in for the attribute.
        var button = Regex.Match(
            code,
            @"<button\b[^>]*" + Regex.Escape(marker) + @"[^>]*>",
            RegexOptions.None,
            TimeSpan.FromSeconds(5));

        Assert.True(button.Success, $"{file} has no <button> carrying '{marker}'.");

        // "Mentions" because some bindings are composite; a binding because `disabled="disabled"` is permanent.
        Assert.True(
            Regex.IsMatch(
                button.Value,
                @"disabled\s*=\s*""@[^""]*\b" + Regex.Escape(flag) + @"\b",
                RegexOptions.None,
                TimeSpan.FromSeconds(5)),
            $"The '{marker}' control in {file} is not disabled by {flag}: {button.Value}");
    }

    [Fact]
    public void No_button_that_submits_a_form_is_left_without_a_disabled_binding()
    {
        // Catches unlisted screens: every type="submit" button needs a binding unless it posts over HTTP.
        var offenders = new List<string>();
        var exemptionsSeen = new List<string>();

        foreach (var file in Directory
                     .EnumerateFiles(SharedMarkup.ComponentsDirectory, "*.razor", SearchOption.AllDirectories)
                     .OrderBy(path => path, StringComparer.Ordinal))
        {
            var relative = Path
                .GetRelativePath(SharedMarkup.ComponentsDirectory, file)
                .Replace('\\', '/');

            var code = WithoutComments(File.ReadAllText(file));
            var isStatic = code.Contains("[ExcludeFromInteractiveRouting]", StringComparison.Ordinal);

            foreach (Match button in Regex.Matches(
                         code,
                         @"<button\b[^>]*>",
                         RegexOptions.None,
                         TimeSpan.FromSeconds(5)))
            {
                if (!button.Value.Contains(@"type=""submit""", StringComparison.Ordinal))
                {
                    continue;
                }

                // Recorded before the binding check, so adding a binding to one of these cannot fail the test.
                if (isStatic || PostsOverHttp(code, button.Index))
                {
                    exemptionsSeen.Add(relative);

                    continue;
                }

                // A binding, not the word: `disabled="disabled"` and `class="btn disabled"` both contain it.
                if (Regex.IsMatch(
                        button.Value,
                        @"disabled\s*=\s*""@",
                        RegexOptions.None,
                        TimeSpan.FromSeconds(5)))
                {
                    continue;
                }

                offenders.Add(relative);
            }
        }

        Assert.True(
            offenders.Count == 0,
            "A <button type=\"submit\"> under Components/ carries no disabled binding, so a second "
                + "click dispatches a second write: " + string.Join(", ", offenders.Distinct()));

        Assert.Equal(
            PostedOverHttpRatherThanACircuit.OrderBy(name => name, StringComparer.Ordinal).ToArray(),
            exemptionsSeen.Distinct().OrderBy(name => name, StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public async Task A_guarded_control_renders_with_no_disabled_attribute_before_anything_is_in_flight()
    {
        // Pins that Blazor omits a false boolean attribute, so an idle bound button is pressable. The
        // dispatcher screen has two independent flags, so a shared or inverted flag would show here.
        var html = await ComponentRenderer.RenderAsync<Web.Components.Pages.Admin.DispatchersPage>(
            parameters: null,
            configureServices: services =>
            {
                services.AddSingleton<ICurrentUser>(new StubAdmin());
                services.AddSingleton<IDispatcherAdministrationService>(new StubDispatchers());
            });

        foreach (var marker in new[] { "dt-dispatcher-create", "dt-dispatcher-save" })
        {
            var button = Regex.Match(
                html,
                @"<button\b[^>]*" + marker + @"[^>]*>",
                RegexOptions.None,
                TimeSpan.FromSeconds(5));

            Assert.True(button.Success, $"The rendered screen has no <button> carrying '{marker}'.");
            Assert.DoesNotContain("disabled", button.Value, StringComparison.Ordinal);
        }
    }

    // Decided by the nearest enclosing form, so a file holding both kinds is read per button.
    private static bool PostsOverHttp(string code, int index)
    {
        var opened = code.LastIndexOf("<form", index, StringComparison.Ordinal);

        if (opened < 0)
        {
            return false;
        }

        var closed = code.LastIndexOf("</form>", index, StringComparison.Ordinal);

        if (closed > opened)
        {
            return false;
        }

        var tag = code.IndexOf('>', opened);

        return tag > 0
            && code[opened..tag].Contains(@"method=""post""", StringComparison.Ordinal);
    }

    // Matched on the declaration, so calls or @onclick references are not mistaken for it.
    private static string? HandlerBody(string code, string handler)
    {
        var declaration = Regex.Match(
            code,
            @"\bTask\s+" + Regex.Escape(handler) + @"\s*\(",
            RegexOptions.None,
            TimeSpan.FromSeconds(5));

        if (!declaration.Success)
        {
            return null;
        }

        var open = code.IndexOf('{', declaration.Index);

        return open < 0 ? null : BlockAt(code, open);
    }

    // Returns a position so the caller can check it precedes the flag's assignment.
    private static int ReturnsEarlyOn(string body, string flag)
    {
        foreach (Match test in Regex.Matches(
                     body, @"\bif\s*\(([^)]*)\)\s*\{", RegexOptions.None, TimeSpan.FromSeconds(5)))
        {
            // Negation is the mutation worth catching: it inverts the guard.
            if (!Regex.IsMatch(
                    test.Groups[1].Value,
                    @"(?<!!\s{0,8})\b" + Regex.Escape(flag) + @"\b",
                    RegexOptions.None,
                    TimeSpan.FromSeconds(5)))
            {
                continue;
            }

            var block = BlockAt(body, body.IndexOf('{', test.Index + test.Length - 1));

            if (block is not null
                && Regex.IsMatch(block, @"\breturn\b", RegexOptions.None, TimeSpan.FromSeconds(5)))
            {
                return test.Index;
            }
        }

        return -1;
    }

    // Brace-matched, not pattern-cut: the capture panel's finally contains a nested loop.
    private static IEnumerable<string> FinallyBodies(string code)
    {
        foreach (Match keyword in Regex.Matches(
                     code, @"\bfinally\b", RegexOptions.None, TimeSpan.FromSeconds(5)))
        {
            var open = code.IndexOf('{', keyword.Index);

            if (open >= 0 && BlockAt(code, open) is { } body)
            {
                yield return body;
            }
        }
    }

    // Ignores quoting; safe because comments are stripped first and no handler has braces in strings.
    private static string? BlockAt(string code, int open)
    {
        if (open < 0 || open >= code.Length || code[open] != '{')
        {
            return null;
        }

        var depth = 0;

        for (var index = open; index < code.Length; index++)
        {
            if (code[index] == '{')
            {
                depth++;
            }

            if (code[index] != '}')
            {
                continue;
            }

            depth--;

            if (depth == 0)
            {
                return code[(open + 1)..index];
            }
        }

        return null;
    }

    // `(?<!:)` keeps URLs such as xmlns="http://..." intact, or a tag would lose its closing `>`.
    private static string WithoutComments(string source)
    {
        source = Regex.Replace(
            source, @"@\*.*?\*@", " ", RegexOptions.Singleline, TimeSpan.FromSeconds(5));

        source = Regex.Replace(
            source, @"/\*.*?\*/", " ", RegexOptions.Singleline, TimeSpan.FromSeconds(5));

        return Regex.Replace(
            source, @"(?<!:)//[^\r\n]*", " ", RegexOptions.None, TimeSpan.FromSeconds(5));
    }

    private sealed class StubAdmin : ICurrentUser
    {
        public bool IsAuthenticated => true;

        public UserId UserId => new(1);

        public UserRole Role => UserRole.Admin;

        public DriverId? DriverId => null;

        public ClientId? ClientId => null;
    }

    private sealed class StubDispatchers : IDispatcherAdministrationService
    {
        private static readonly DispatcherAccount[] Accounts =
        [
            new(new UserId(21), "Ігор", "Ковальчук", "ihor@drivetrack.test"),
        ];

        public Task<DispatcherAccount> CreateAsync(
            CreateDispatcherCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("A static render must not write.");

        public Task<Paged<DispatcherAccount>> ListAsync(
            ListDispatchersQuery query,
            CancellationToken cancellationToken) =>
            Task.FromResult(TestPage.Of<DispatcherAccount>(Accounts, query.Offset, query.Limit));

        public Task<DispatcherAccount> GetAsync(UserId userId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("A rendered screen does not read one dispatcher.");

        public Task<DispatcherAccount> UpdateAsync(
            UserId userId,
            UpdateDispatcherCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("A static render must not write.");

        public Task DeleteAsync(UserId userId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("A static render must not write.");
    }
}
