using System.Text.RegularExpressions;
using DriveTrack.Integration.Tests.Support;

namespace DriveTrack.Integration.Tests.Components;

public class ShellRoutingTests
{
    private static string WebProject => RepositoryLayout.ProjectDirectory("DriveTrack.Web");

    [Fact]
    public void The_shell_keeps_the_one_render_mode_with_prerendering_off()
    {
        // Prerendering off keeps protected content out of the response.
        var shell = SharedMarkup.ReadComponent("App.razor");

        Assert.Contains("new InteractiveServerRenderMode(prerender: false)", shell, StringComparison.Ordinal);
        Assert.Contains(@"<Routes @rendermode=""PageRenderMode"" />", shell, StringComparison.Ordinal);
        Assert.Contains(@"<HeadOutlet @rendermode=""PageRenderMode"" />", shell, StringComparison.Ordinal);

        // App.razor itself stays statically rendered: it is the document, and a document that waits
        // on a circuit has nothing to show while it waits.
        var directive = Regex.Match(
            shell,
            @"^\s*@rendermode\b",
            RegexOptions.Multiline,
            TimeSpan.FromSeconds(5));

        Assert.False(directive.Success, "App.razor declares a @rendermode of its own.");
    }

    [Fact]
    public void Neither_authorization_fragment_can_render_the_protected_component()
    {
        // A route view or an @Body inside either fragment would put the protected screen's
        // markup into the response of the very request that refused it.
        var routes = SharedMarkup.ReadComponent("Routes.razor");

        foreach (var fragment in new[] { "Authorizing", "NotAuthorized" })
        {
            var body = Between(routes, $"<{fragment}>", $"</{fragment}>");

            Assert.DoesNotContain("RouteView", body, StringComparison.Ordinal);
            Assert.DoesNotContain("@Body", body, StringComparison.Ordinal);
            Assert.DoesNotContain("routeData", body, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_refused_caller_is_routed_by_the_function_that_knows_the_difference()
    {
        var routes = SharedMarkup.ReadComponent("Routes.razor");

        Assert.Contains("<RedirectOnAuthFailure />", routes, StringComparison.Ordinal);

        Assert.False(
            File.Exists(Path.Combine(
                SharedMarkup.ComponentsDirectory, "Account", "RedirectToSignIn.razor")),
            "RedirectToSignIn.razor still exists beside RedirectOnAuthFailure.");
    }

    [Fact]
    public void The_cookie_handler_sends_a_forbidden_caller_to_the_access_denied_page()
    {
        var program = File.ReadAllText(Path.Combine(WebProject, "Program.cs"));

        Assert.Contains(@"options.AccessDeniedPath = ""/access-denied"";", program, StringComparison.Ordinal);
        Assert.Contains(@"options.LoginPath = ""/sign-in"";", program, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("NotFoundPage.razor", "/not-found")]
    [InlineData("AccessDeniedPage.razor", "/access-denied")]
    [InlineData("ErrorPage.razor", "/Error")]
    public void A_dead_end_page_has_a_heading_and_a_way_out(string fileName, string route)
    {
        var page = SharedMarkup.ReadComponent("Pages", fileName);

        Assert.Contains($@"@page ""{route}""", page, StringComparison.Ordinal);

        // <h1> rather than <h3>: `FocusOnNavigate Selector="h1"` in Routes.razor looks for one, and
        // on a page without it a keyboard user keeps the focus the previous screen had.
        Assert.Contains("<h1", page, StringComparison.Ordinal);

        Assert.Contains("href=", page, StringComparison.Ordinal);
        Assert.Contains(@"@Localizer[""BackToHome""]", page, StringComparison.Ordinal);

        Assert.Contains("<Icon Name=\"IconName.Back\" />", page, StringComparison.Ordinal);
    }

    [Fact]
    public void The_access_denied_page_cannot_refuse_the_caller_it_exists_to_explain_things_to()
    {
        // Without [AllowAnonymous] the page is subject to the same decision that sent the caller
        // here, and the redirect loops.
        var page = SharedMarkup.ReadComponent("Pages", "Errors", "AccessDeniedPage.razor");

        Assert.Contains("@attribute [AllowAnonymous]", page, StringComparison.Ordinal);

        // ICurrentUser.Role throws for an anonymous caller, so the signed-in route back is read
        // only behind IsAuthenticated - and the anonymous branch has a route back of its own.
        Assert.Contains("@if (Caller.IsAuthenticated)", page, StringComparison.Ordinal);
        Assert.Contains("@if (!Caller.IsAuthenticated)", page, StringComparison.Ordinal);
        Assert.Contains("LandingRoute.For(Caller.Role)", page, StringComparison.Ordinal);
    }

    [Fact]
    public void The_landing_page_sends_a_signed_in_caller_where_their_role_lands()
    {
        // A hardcoded `profile` here would be a second answer to a question LandingRoute
        // already owns, and the two would diverge the first time a role got a dashboard.
        var home = SharedMarkup.ReadComponent("Pages", "HomePage.razor");

        Assert.Contains("LandingRoute.For(Caller.Role)", home, StringComparison.Ordinal);
        Assert.DoesNotContain(@"href=""profile""", home, StringComparison.Ordinal);

        // The profile addresses the page writes itself are My profile, in the account menu and again
        // in the phone's menu, which stands in for it on a phone; every other way to the profile is
        // LandingRoute's answer.
        Assert.Equal(2, SharedMarkup.Occurrences(home, "href=\"/profile\""));
        Assert.Matches(
            @"id=""dt-landing-account-menu""[^>]*popover[^>]*>\s*<a\b[^>]*href=""/profile""",
            home);

        // Every action carries a named glyph; adding one must update this count deliberately.
        Assert.Equal(25, SharedMarkup.Occurrences(home, "<Icon Name="));

        Assert.Contains("@if (Caller.IsAuthenticated)", home, StringComparison.Ordinal);
        Assert.Contains("@if (!Caller.IsAuthenticated)", home, StringComparison.Ordinal);
    }

    private static string Between(string source, string opening, string closing)
    {
        var start = source.IndexOf(opening, StringComparison.Ordinal);

        Assert.True(start >= 0, $"Routes.razor has no {opening} fragment.");

        var end = source.IndexOf(closing, start, StringComparison.Ordinal);

        Assert.True(end > start, $"Routes.razor never closes its {opening} fragment.");

        return source[(start + opening.Length)..end];
    }
}
