using System.Net;
using System.Text.RegularExpressions;
using DriveTrack.Application.Accounts;
using DriveTrack.Application.Accounts.Authentication;
using DriveTrack.Application.Accounts.Profile;
using DriveTrack.Application.Authorization;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Drivers;
using DriveTrack.Integration.Tests.Support;
using DriveTrack.Web.Components.Pages.Accounts;
using Microsoft.Extensions.DependencyInjection;

namespace DriveTrack.Integration.Tests.Components;

public class ProfileScreenTests
{
    private static readonly Regex PageHead = new(
        @"<div\b[^>]*class=""[^""]*\bdt-page-head\b[^""]*""[^>]*>(?<body>.*?)</div>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    [Fact]
    public async Task The_screen_carries_its_heading_in_the_shared_page_head_and_nothing_beside_it()
    {
        // <h1>: FocusOnNavigate in Routes.razor looks for one.
        var html = await RenderAsync(Client());

        var head = PageHead.Match(html);

        Assert.True(head.Success, "The screen has no heading row.");

        var body = head.Groups["body"].Value;

        Assert.Contains("<h1", body, StringComparison.Ordinal);

        Assert.Contains("<svg", body, StringComparison.Ordinal);

        Assert.DoesNotContain("<button", body, StringComparison.Ordinal);

        foreach (var action in new[] { "dt-profile-edit", "dt-profile-password", "dt-profile-email" })
        {
            Assert.DoesNotContain(action, body, StringComparison.Ordinal);
            Assert.Equal(1, SharedMarkup.Occurrences(html, action));
        }
    }

    [Fact]
    public async Task The_screen_offers_an_edit_a_password_change_and_an_address_change()
    {
        var html = await RenderAsync(Client());

        Assert.Equal(3, SharedMarkup.Occurrences(html, @"class=""dt-dialog"""));
        Assert.Contains(@"aria-modal=""true""", html, StringComparison.Ordinal);

        foreach (var action in new[] { "dt-profile-edit", "dt-profile-password", "dt-profile-email" })
        {
            Assert.Equal(1, SharedMarkup.Occurrences(html, action));
        }

        foreach (var save in new[] { "dt-profile-save", "dt-password-save", "dt-email-save" })
        {
            Assert.Contains(save, html, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task The_screen_still_reads_out_the_profile_it_is_about_to_edit()
    {
        var html = await RenderAsync(Driver());
        var text = WebUtility.HtmlDecode(html);

        Assert.Contains("Ігор", text, StringComparison.Ordinal);
        Assert.Contains("Ковальчук", text, StringComparison.Ordinal);
        Assert.Contains("ihor@drivetrack.test", text, StringComparison.Ordinal);
        Assert.Contains("AB123456", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Only_a_client_is_offered_a_phone_number()
    {
        // A static render cannot reach the click that fills the box, so the stored number is asserted in the read-only row.
        var client = await RenderAsync(Client());

        Assert.Contains(@"id=""profile-phone""", client, StringComparison.Ordinal);

        var row = SharedMarkup.TextOf(
            WebUtility.HtmlDecode(SharedMarkup.ElementWithClass(client, "dl", "dt-profile-facts")));

        Assert.Contains("+380441234567", row, StringComparison.Ordinal);

        foreach (var profile in new[] { Dispatcher(), Driver(), Admin() })
        {
            var html = await RenderAsync(profile);

            Assert.DoesNotContain(@"id=""profile-phone""", html, StringComparison.Ordinal);

            Assert.DoesNotContain("+380", WebUtility.HtmlDecode(html), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task No_password_box_is_ever_pre_filled()
    {
        var html = await RenderAsync(Client());

        foreach (var id in new[]
        {
            "profile-current-password",
            "profile-new-password",
            "profile-new-password-confirmation",
        })
        {
            var box = Regex.Match(
                html,
                @"<input[^>]*id=""" + id + @"""[^>]*>",
                RegexOptions.None,
                TimeSpan.FromSeconds(5));

            Assert.True(box.Success, $"The password dialog has no '{id}' field.");
            Assert.Contains(@"type=""password""", box.Value, StringComparison.Ordinal);
            Assert.DoesNotContain("value=", box.Value, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Every_word_the_screen_renders_of_its_own_is_Ukrainian()
    {
        var html = await RenderAsync(Client());

        var chrome = new List<string>();

        chrome.AddRange(Matches(html, @"<h1[^>]*>(?<body>.*?)</h1>"));
        chrome.AddRange(Matches(html, @"<h2[^>]*dt-dialog-title[^>]*>(?<body>.*?)</h2>"));
        chrome.AddRange(Matches(html, @"<label[^>]*>(?<body>.*?)</label>"));
        chrome.AddRange(Matches(html, @"<dt[^>]*>(?<body>.*?)</dt>"));

        Assert.NotEmpty(chrome);

        foreach (var action in new[]
        {
            "dt-profile-edit",
            "dt-profile-password",
            "dt-profile-email",
            "dt-profile-save",
            "dt-profile-cancel",
            "dt-password-save",
            "dt-password-cancel",
            "dt-email-save",
            "dt-email-cancel",
        })
        {
            var body = SharedMarkup.ElementWithClass(html, "button", action);

            Assert.Contains("<svg", body, StringComparison.Ordinal);

            chrome.Add(body);
        }

        foreach (var fragment in chrome)
        {
            var text = SharedMarkup.TextOf(fragment);

            Assert.True(SharedMarkup.IsUkrainian(text), $"A rendered fragment reads '{text}'.");
            Assert.False(SharedMarkup.HasLatinWord(text), $"A rendered fragment reads '{text}'.");
        }
    }

    [Fact]
    public void The_form_leaves_the_phone_number_absent_for_a_caller_who_has_no_row_for_one()
    {
        // A present null instead would refuse a dispatcher's own rename on every save.
        var dispatcher = ProfileEdit.ToProfileCommand("Ігор", "Ковальчук", null, isClient: false);

        Assert.False(dispatcher.PhoneNumber.HasValue);
        Assert.True(dispatcher.FirstName.HasValue);
        Assert.Equal("Ігор", dispatcher.FirstName.Value);

        // A client's present null asks to clear the number, which the merged state refuses.
        var client = ProfileEdit.ToProfileCommand("Олена", "Петренко", "+380441234567", isClient: true);

        Assert.True(client.PhoneNumber.HasValue);
        Assert.Equal("+380441234567", client.PhoneNumber.Value);

        var cleared = ProfileEdit.ToProfileCommand("Олена", "Петренко", null, isClient: true);

        Assert.True(cleared.PhoneNumber.HasValue);
        Assert.Null(cleared.PhoneNumber.Value);
    }

    [Fact]
    public void The_edit_form_opens_carrying_the_stored_profile()
    {
        // A static render cannot reach the click that calls Fill; a dropped line would send a present-null name (422)
        // while the test above still passes.
        var form = new ProfileEditForm();

        form.Fill(Client());

        Assert.Equal("Олена", form.FirstName, StringComparer.Ordinal);
        Assert.Equal("Петренко", form.LastName, StringComparer.Ordinal);
        Assert.Equal("+380441234567", form.PhoneNumber, StringComparer.Ordinal);

        Assert.Null(form.CurrentPassword);
        Assert.Null(form.NewPassword);
        Assert.Null(form.NewPasswordConfirmation);

        // The phone resets to null rather than keeping a stale number from the previous fill.
        form.Fill(Dispatcher());

        Assert.Null(form.PhoneNumber);
    }

    [Fact]
    public void The_screen_takes_no_authorization_decision_of_its_own()
    {
        // RequireSelf in IUserService is the only refusal; a page role or <AuthorizeView> would be a second copy.
        var screen = SharedMarkup.ReadComponent("Pages", "Accounts", "ProfilePage.razor");

        Assert.Contains("@attribute [Authorize]", screen, StringComparison.Ordinal);

        var markup = Regex.Replace(
            screen, @"@\*.*?\*@", " ", RegexOptions.Singleline, TimeSpan.FromSeconds(5));

        Assert.DoesNotContain("<AuthorizeView", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("[Authorize(Roles", markup, StringComparison.Ordinal);
    }

    private static IEnumerable<string> Matches(string html, string pattern) =>
        Regex.Matches(html, pattern, RegexOptions.Singleline, TimeSpan.FromSeconds(5))
            .Select(match => match.Groups["body"].Value);

    private static UserProfile Client() =>
        new(
            new UserId(11),
            "Олена",
            "Петренко",
            "olena@drivetrack.test",
            UserRole.Client,
            LicenseNumber: null,
            PhoneNumber: "+380441234567");

    private static UserProfile Dispatcher() =>
        new(
            new UserId(21),
            "Ігор",
            "Ковальчук",
            "ihor@drivetrack.test",
            UserRole.Dispatcher,
            LicenseNumber: null,
            PhoneNumber: null);

    private static UserProfile Admin() =>
        new(
            new UserId(41),
            "Марія",
            "Коваль",
            "maria@drivetrack.test",
            UserRole.Admin,
            LicenseNumber: null,
            PhoneNumber: null);

    private static UserProfile Driver() =>
        new(
            new UserId(31),
            "Ігор",
            "Ковальчук",
            "ihor@drivetrack.test",
            UserRole.Driver,
            LicenseNumber: "AB123456",
            PhoneNumber: null);

    private static Task<string> RenderAsync(UserProfile profile) =>
        ComponentRenderer.RenderAsync<Web.Components.Pages.Accounts.ProfilePage>(
            parameters: null,
            configureServices: services =>
            {
                services.AddSingleton<ICurrentUser>(new StubCaller(profile));
                services.AddSingleton<IUserService>(new StubUsers(profile));
            });

    private sealed class StubCaller(UserProfile profile) : ICurrentUser
    {
        public bool IsAuthenticated => true;

        public UserId UserId => profile.UserId;

        public UserRole Role => profile.Role;

        public DriverId? DriverId => null;

        public ClientId? ClientId => null;
    }

    // Every write throws, so a screen that wrote during render would fail loudly.
    private sealed class StubUsers(UserProfile profile) : IUserService
    {
        public Task<UserProfile> GetProfileAsync(UserId userId, CancellationToken cancellationToken) =>
            Task.FromResult(profile);

        public Task<AuthenticatedSession> RegisterClientAsync(
            RegisterClientCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("A rendered profile does not open an account.");

        public Task<AuthenticatedSession> SignInAsync(
            SignInCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("A rendered profile does not sign anybody in.");

        public Task<UserProfile> UpdateProfileAsync(
            UserId userId,
            UpdateProfileCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("A static render must not write.");

        public Task ChangePasswordAsync(
            UserId userId,
            ChangePasswordCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("A static render must not write.");

        public Task<UserProfile> ChangeEmailAsync(
            UserId userId,
            ChangeEmailCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("A static render must not write.");
    }
}
