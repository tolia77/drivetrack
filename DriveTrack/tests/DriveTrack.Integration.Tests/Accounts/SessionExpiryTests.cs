using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Integration.Tests.Support;
using DriveTrack.Web.Components.Routing;

namespace DriveTrack.Integration.Tests.Accounts;

public class SessionExpiryTests
{
    private static readonly string ComponentsDirectory = Path.Combine(
        RepositoryLayout.ProjectDirectory("DriveTrack.Web"),
        "Components");

    [Fact]
    public void The_contracts_unauthenticated_code_is_recognised()
    {
        Assert.True(SessionExpiry.IsExpired(
            new ForbiddenException(ErrorCode.AUTH_UNAUTHENTICATED, "The cookie is gone.")));
    }

    [Fact]
    public void A_wrapped_unauthenticated_failure_is_still_recognised()
    {
        // Failures in OnInitializedAsync reach an ErrorBoundary wrapped.
        var wrapped = new InvalidOperationException(
            "Rendering failed.",
            new InvalidOperationException(
                "Component lifecycle failed.",
                new ForbiddenException(ErrorCode.AUTH_UNAUTHENTICATED, "The cookie is gone.")));

        Assert.True(SessionExpiry.IsExpired(wrapped));
    }

    [Theory]
    [InlineData(ErrorCode.AUTH_FORBIDDEN)]
    [InlineData(ErrorCode.COMMON_NOT_FOUND)]
    [InlineData(ErrorCode.AUTH_INVALID_CREDENTIALS)]
    public void Another_contract_failure_is_not_an_expired_session(ErrorCode code)
    {
        Assert.False(SessionExpiry.IsExpired(new ForbiddenException(code, "Refused.")));
    }

    [Fact]
    public void An_unrelated_failure_is_not_an_expired_session()
    {
        Assert.False(SessionExpiry.IsExpired(new InvalidOperationException("boom")));
        Assert.False(SessionExpiry.IsExpired(failure: null));
    }

    [Fact]
    public void Every_screens_body_is_inside_the_one_boundary()
    {
        var layout = File.ReadAllText(Path.Combine(ComponentsDirectory, "Layout", "MainLayout.razor"));

        var start = layout.IndexOf("<SessionExpiryBoundary>", StringComparison.Ordinal);
        var body = layout.IndexOf("@Body", StringComparison.Ordinal);
        var end = layout.IndexOf("</SessionExpiryBoundary>", StringComparison.Ordinal);

        Assert.True(start >= 0, "MainLayout does not use the session-expiry boundary.");
        Assert.InRange(body, start, end);
    }

    [Fact]
    public void The_boundary_is_the_only_one_in_the_shell()
    {
        var offenders = Directory
            .GetFiles(ComponentsDirectory, "*.razor", SearchOption.AllDirectories)
            .Where(path => !Path.GetFileName(path).Equals("SessionExpiryBoundary.razor", StringComparison.Ordinal))
            .Where(path => File.ReadAllText(path).Contains("<ErrorBoundary", StringComparison.Ordinal))
            .Select(Path.GetFileName)
            .ToArray();

        Assert.Empty(offenders);
    }

    [Fact]
    public void An_expired_session_is_reported_with_the_expired_notice()
    {
        Assert.Equal(
            SessionExpiry.ExpiredNoticeKey,
            SessionExpiry.NoticeKey(
                new ForbiddenException(ErrorCode.AUTH_UNAUTHENTICATED, "The cookie is gone.")));
    }

    [Fact]
    public void Anything_else_is_reported_with_the_unexpected_notice()
    {
        Assert.Equal(
            SessionExpiry.UnexpectedNoticeKey,
            SessionExpiry.NoticeKey(new InvalidOperationException("boom")));
        Assert.Equal(
            SessionExpiry.UnexpectedNoticeKey,
            SessionExpiry.NoticeKey(
                new ForbiddenException(ErrorCode.AUTH_FORBIDDEN, "Not yours.")));
    }

    [Fact]
    public void The_boundary_renders_the_notice_the_rule_chose_and_offers_the_way_back()
    {
        var boundary = File.ReadAllText(
            Path.Combine(ComponentsDirectory, "Routing", "SessionExpiryBoundary.razor"));

        Assert.Contains("SessionExpiry.NoticeKey(failure)", boundary, StringComparison.Ordinal);
        Assert.Contains("notice == SessionExpiry.ExpiredNoticeKey", boundary, StringComparison.Ordinal);
        Assert.Contains("@Localizer[\"SessionExpired\"]", boundary, StringComparison.Ordinal);
        Assert.Contains("href=\"/sign-in\"", boundary, StringComparison.Ordinal);
    }

    // An ErrorBoundary latches, and MainLayout keeps one for the circuit's lifetime.
    [Fact]
    public void The_boundary_recovers_when_the_location_changes()
    {
        var boundary = File.ReadAllText(
            Path.Combine(ComponentsDirectory, "Routing", "SessionExpiryBoundary.razor"));

        Assert.Contains("Navigation.LocationChanged += Recover", boundary, StringComparison.Ordinal);
        Assert.Contains("Navigation.LocationChanged -= Recover", boundary, StringComparison.Ordinal);
        Assert.Contains("_boundary?.Recover()", boundary, StringComparison.Ordinal);
    }

    [Fact]
    public void A_screen_whose_caller_has_gone_raises_the_code_the_boundary_reads()
    {
        var profile = File.ReadAllText(Path.Combine(ComponentsDirectory, "Pages", "Accounts", "ProfilePage.razor"));

        Assert.Contains("!Caller.IsAuthenticated", profile, StringComparison.Ordinal);
        Assert.Contains("ErrorCode.AUTH_UNAUTHENTICATED", profile, StringComparison.Ordinal);
    }
}
