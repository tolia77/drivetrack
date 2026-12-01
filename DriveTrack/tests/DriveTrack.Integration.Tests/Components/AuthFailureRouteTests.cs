using System.Text.RegularExpressions;
using DriveTrack.Web.Components.Routing;

namespace DriveTrack.Integration.Tests.Components;

public class AuthFailureRouteTests
{
    [Fact]
    public void An_authenticated_caller_who_is_refused_is_told_they_lack_access()
    {
        Assert.Equal("/access-denied", AuthFailureRoute.For(isAuthenticated: true));
    }

    [Fact]
    public void An_anonymous_caller_is_sent_to_sign_in()
    {
        Assert.Equal("/sign-in", AuthFailureRoute.For(isAuthenticated: false));
    }

    [Fact]
    public void The_two_answers_are_different_routes()
    {
        // Pins the split itself, which two literal assertions alone would not.
        Assert.NotEqual(
            AuthFailureRoute.For(isAuthenticated: true),
            AuthFailureRoute.For(isAuthenticated: false),
            StringComparer.Ordinal);
    }

    [Fact]
    public void The_route_view_redirect_asks_the_function_rather_than_deciding_for_itself()
    {
        var source = SharedMarkup.ReadComponent("Routing", "RedirectOnAuthFailure.razor");

        Assert.Contains("AuthFailureRoute.For(", source, StringComparison.Ordinal);

        Assert.DoesNotContain(@"NavigateTo(""/", source, StringComparison.Ordinal);
    }

    [Fact]
    public void The_route_view_redirect_renders_nothing_on_either_path()
    {
        var source = SharedMarkup.ReadComponent("Routing", "RedirectOnAuthFailure.razor");

        var markup = StripNonMarkup(source);
        var tag = Regex.Match(markup, "<[A-Za-z]", RegexOptions.None, TimeSpan.FromSeconds(5));

        Assert.False(
            tag.Success,
            $"RedirectOnAuthFailure renders markup:{Environment.NewLine}{markup}");
    }

    private static string StripNonMarkup(string source)
    {
        source = Regex.Replace(source, @"@\*.*?\*@", " ", RegexOptions.Singleline, TimeSpan.FromSeconds(5));

        var code = source.IndexOf("@code", StringComparison.Ordinal);

        return code >= 0 ? source[..code] : source;
    }
}
