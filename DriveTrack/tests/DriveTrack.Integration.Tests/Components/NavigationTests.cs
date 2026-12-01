using System.Text.RegularExpressions;
using DriveTrack.Domain.Accounts;
using DriveTrack.Integration.Tests.Support;
using DriveTrack.Web.Components.Layout;
using DriveTrack.Web.Components.Pages;
using DriveTrack.Web.Components.Routing;

namespace DriveTrack.Integration.Tests.Components;

public class NavigationTests
{
    [Theory]
    [InlineData(UserRole.Admin)]
    [InlineData(UserRole.Dispatcher)]
    [InlineData(UserRole.Driver)]
    [InlineData(UserRole.Client)]
    public void Every_role_is_offered_somewhere_to_go(UserRole role)
    {
        // Total over the enum: a silent default would give a role an empty menu indistinguishable from loading.
        var destinations = NavDestinations.For(role);

        Assert.NotEmpty(destinations);
        Assert.Contains(NavDestination.Profile, destinations);
    }

    [Fact]
    public void A_role_the_table_does_not_know_fails_loudly()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => NavDestinations.For((UserRole)999));
    }

    [Theory]
    [InlineData(UserRole.Admin, true, true)]
    [InlineData(UserRole.Dispatcher, true, false)]
    [InlineData(UserRole.Driver, false, false)]
    [InlineData(UserRole.Client, false, false)]
    public void The_two_administration_rosters_are_offered_to_the_roles_that_have_a_use_for_them(
        UserRole role,
        bool clients,
        bool dispatchers)
    {
        var destinations = NavDestinations.For(role);

        Assert.Equal(clients, destinations.Contains(NavDestination.Clients));
        Assert.Equal(dispatchers, destinations.Contains(NavDestination.Dispatchers));
    }

    [Theory]
    [InlineData(UserRole.Admin, true)]
    [InlineData(UserRole.Dispatcher, false)]
    [InlineData(UserRole.Driver, false)]
    [InlineData(UserRole.Client, false)]
    public void The_notification_log_is_offered_to_the_administrator_and_to_nobody_else(
        UserRole role,
        bool notifications)
    {
        // Pins the tier: the source counts below would not notice the link moving to more roles.
        Assert.Equal(
            notifications,
            NavDestinations.For(role).Contains(NavDestination.Notifications));
    }

    [Theory]
    [InlineData(UserRole.Admin, false)]
    [InlineData(UserRole.Dispatcher, true)]
    [InlineData(UserRole.Driver, true)]
    [InlineData(UserRole.Client, false)]
    public void Chat_is_offered_to_its_two_participants_and_to_nobody_else(UserRole role, bool chat)
    {
        // Admins are offered less than dispatchers on purpose: they are not chat participants.
        Assert.Equal(chat, NavDestinations.For(role).Contains(NavDestination.Chat));
    }

    [Theory]
    [InlineData(UserRole.Admin, true)]
    [InlineData(UserRole.Dispatcher, true)]
    [InlineData(UserRole.Driver, false)]
    [InlineData(UserRole.Client, true)]
    public void Reviews_are_offered_to_everyone_but_the_party_they_judge(UserRole role, bool reviews)
    {
        Assert.Equal(reviews, NavDestinations.For(role).Contains(NavDestination.Reviews));
    }

    [Theory]
    [InlineData(UserRole.Admin, true, false)]
    [InlineData(UserRole.Dispatcher, true, false)]
    [InlineData(UserRole.Driver, false, true)]
    [InlineData(UserRole.Client, false, false)]
    public void The_two_shift_screens_are_offered_to_the_roles_that_have_one(
        UserRole role,
        bool shifts,
        bool myShifts)
    {
        var destinations = NavDestinations.For(role);

        Assert.Equal(shifts, destinations.Contains(NavDestination.Shifts));
        Assert.Equal(myShifts, destinations.Contains(NavDestination.MyShifts));
    }

    [Theory]
    [InlineData(UserRole.Admin, true)]
    [InlineData(UserRole.Dispatcher, true)]
    [InlineData(UserRole.Driver, false)]
    [InlineData(UserRole.Client, false)]
    public void The_dashboard_is_offered_to_the_two_roles_that_run_dispatch(UserRole role, bool dashboard)
    {
        Assert.Equal(dashboard, NavDestinations.For(role).Contains(NavDestination.Dashboard));
    }

    [Fact]
    public void An_anonymous_caller_is_offered_no_destinations()
    {
        Assert.Empty(NavDestinations.Anonymous);
    }

    [Fact]
    public void The_menu_renders_exactly_one_block_per_destination()
    {
        // A switch decides which destinations; one literal @if per destination decides how. A computed key
        // would look unused to the closed-catalogue check.
        var menu = SharedMarkup.ReadComponent("Layout", "NavMenu.razor");

        foreach (var destination in Enum.GetValues<NavDestination>())
        {
            Assert.Equal(
                1,
                SharedMarkup.Occurrences(menu, $"destinations.Contains(NavDestination.{destination})"));
        }

        var referenced = Regex.Matches(
                menu,
                @"destinations\.Contains\(NavDestination\.(?<name>[A-Za-z]+)\)",
                RegexOptions.None,
                TimeSpan.FromSeconds(5))
            .Select(match => match.Groups["name"].Value)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(Enum.GetValues<NavDestination>().Length, referenced.Length);
    }

    [Fact]
    public void The_menu_reads_the_caller_once_and_only_behind_the_authenticated_check()
    {
        // ICurrentUser.Role throws for an anonymous caller.
        var menu = SharedMarkup.ReadComponent("Layout", "NavMenu.razor");

        Assert.Contains("@inject ICurrentUser Caller", menu, StringComparison.Ordinal);
        Assert.Equal(1, SharedMarkup.Occurrences(menu, "Caller.Role"));
        Assert.Contains(
            "isSignedIn ? NavDestinations.For(Caller.Role) : NavDestinations.Anonymous",
            menu,
            StringComparison.Ordinal);
    }

    [Fact]
    public void No_navigation_icon_is_markup_with_nothing_behind_it()
    {
        var menu = SharedMarkup.ReadComponent("Layout", "NavMenu.razor");
        var stylesheet = SharedMarkup.ReadComponent("Layout", "NavMenu.razor.css");

        Assert.DoesNotContain("bi-", menu, StringComparison.Ordinal);
        Assert.DoesNotContain(@"class=""bi", menu, StringComparison.Ordinal);
        Assert.DoesNotContain(".bi-house-door-fill-nav-menu {", stylesheet, StringComparison.Ordinal);

        // Moves with the destination table on purpose: adding a link must be a deliberate edit here.
        Assert.Equal(18, SharedMarkup.Occurrences(menu, "<Icon Name="));
    }

    [Fact]
    public void The_product_name_and_mark_travel_together_in_the_shell()
    {
        var menu = SharedMarkup.ReadComponent("Layout", "NavMenu.razor");
        var layout = SharedMarkup.ReadComponent("Layout", "MainLayout.razor");

        var brand = SharedMarkup.ElementWithClass(menu, "a", "dt-nav__brand");

        Assert.Contains("<Icon Name=", brand, StringComparison.Ordinal);
        Assert.Contains("DriveTrack", brand, StringComparison.Ordinal);

        Assert.Contains("<NavMenu />", layout, StringComparison.Ordinal);
    }

    // Rendered: source assertions cannot tell a signed-in menu from an anonymous one.

    [Theory]
    [InlineData(UserRole.Admin)]
    [InlineData(UserRole.Dispatcher)]
    [InlineData(UserRole.Driver)]
    [InlineData(UserRole.Client)]
    public async Task A_signed_in_caller_is_offered_every_destination_their_role_has(UserRole role)
    {
        var html = await ShellCaller.RenderAsync<NavMenu>(role);
        var links = Hrefs(html);

        Assert.Contains("profile", links);

        Assert.Contains(string.Empty, links);
        Assert.DoesNotContain(string.Empty, Hrefs(html[html.IndexOf("dt-nav__links", StringComparison.Ordinal)..]));

        var me = SharedMarkup.ElementWithClass(html, "a", "dt-nav__me");

        Assert.Matches(@"<a[^>]*class=""dt-nav__me""[^>]*href=""profile""", html);
        Assert.Contains("Ірина Бондар", System.Net.WebUtility.HtmlDecode(me), StringComparison.Ordinal);
        Assert.Equal(1, SharedMarkup.Occurrences(html, @"href=""profile"""));

        var runsDispatch = role is UserRole.Admin or UserRole.Dispatcher;

        Assert.Equal(runsDispatch, links.Contains("drivers"));
        Assert.Equal(runsDispatch, links.Contains("vehicles"));

        Assert.Equal(runsDispatch, links.Contains("deliveries"));
        Assert.Equal(!runsDispatch, links.Contains("my-deliveries"));

        Assert.Contains("action=\"/sign-out\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("sign-in", links);
        Assert.DoesNotContain("register", links);

        var destinations = NavDestinations.For(role);

        Assert.Equal(destinations.Contains(NavDestination.Clients), links.Contains("clients"));
        Assert.Equal(destinations.Contains(NavDestination.Dispatchers), links.Contains("dispatchers"));

        Assert.Equal(
            destinations.Contains(NavDestination.Notifications),
            links.Contains("notifications"));
        Assert.Equal(role == UserRole.Admin, links.Contains("notifications"));

        // Also a literal role test, so the table and the product decision must agree.
        Assert.Equal(destinations.Contains(NavDestination.Chat), links.Contains("chat"));
        Assert.Equal(role is UserRole.Dispatcher or UserRole.Driver, links.Contains("chat"));

        Assert.Equal(destinations.Contains(NavDestination.Reviews), links.Contains("reviews"));
        Assert.Equal(role != UserRole.Driver, links.Contains("reviews"));

        Assert.Equal(destinations.Contains(NavDestination.Shifts), links.Contains("shifts"));
        Assert.Equal(runsDispatch, links.Contains("shifts"));

        Assert.Equal(destinations.Contains(NavDestination.MyShifts), links.Contains("my-shifts"));
        Assert.Equal(role == UserRole.Driver, links.Contains("my-shifts"));

        Assert.Equal(destinations.Contains(NavDestination.Dashboard), links.Contains("dashboard"));
        Assert.Equal(runsDispatch, links.Contains("dashboard"));

        if (runsDispatch)
        {
            // Read from the list itself: the brand above carries its own link.
            var list = html[html.IndexOf("dt-nav__links", StringComparison.Ordinal)..];

            Assert.Equal("dashboard", Hrefs(list)[0]);
        }
    }

    [Fact]
    public async Task Only_an_administrator_is_offered_the_dispatcher_roster()
    {
        // A flat claim too: a parameterised assertion can be true of the wrong table.
        var admin = Hrefs(await ShellCaller.RenderAsync<NavMenu>(UserRole.Admin));
        var dispatcher = Hrefs(await ShellCaller.RenderAsync<NavMenu>(UserRole.Dispatcher));
        var driver = Hrefs(await ShellCaller.RenderAsync<NavMenu>(UserRole.Driver));
        var client = Hrefs(await ShellCaller.RenderAsync<NavMenu>(UserRole.Client));

        Assert.Contains("clients", admin);
        Assert.Contains("dispatchers", admin);

        Assert.Contains("clients", dispatcher);
        Assert.DoesNotContain("dispatchers", dispatcher);

        foreach (var links in new[] { driver, client })
        {
            Assert.DoesNotContain("clients", links);
            Assert.DoesNotContain("dispatchers", links);
        }
    }

    [Fact]
    public async Task An_anonymous_visitor_is_offered_the_way_in_and_never_the_way_out()
    {
        var html = await ShellCaller.RenderAsync<NavMenu>(role: null);
        var links = Hrefs(html);

        Assert.Contains("sign-in", links);
        Assert.Contains("register", links);

        Assert.Contains(string.Empty, links);
        Assert.DoesNotContain(string.Empty, Hrefs(html[html.IndexOf("dt-nav__links", StringComparison.Ordinal)..]));

        Assert.DoesNotContain("profile", links);
        Assert.DoesNotContain("drivers", links);
        Assert.DoesNotContain("vehicles", links);
        Assert.DoesNotContain("deliveries", links);
        Assert.DoesNotContain("my-deliveries", links);
        Assert.DoesNotContain("/sign-out", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(UserRole.Admin)]
    [InlineData(UserRole.Client)]
    public async Task The_brand_is_rendered_for_every_caller(UserRole? role)
    {
        var html = await ShellCaller.RenderAsync<NavMenu>(role);
        var brand = SharedMarkup.ElementWithClass(html, "a", "dt-nav__brand");

        Assert.Contains("<svg", brand, StringComparison.Ordinal);
        Assert.Contains("DriveTrack", brand, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(UserRole.Driver)]
    public async Task The_phone_menu_renders_closed_and_says_so(UserRole? role)
    {
        // A menu served open would cover a phone screen. No aria-expanded: <summary> reports its own state.
        var html = await ShellCaller.RenderAsync<NavMenu>(role);

        var disclosure = Regex.Match(
            html,
            @"<details\b[^>]*\bdt-nav__disclosure\b[^>]*>",
            RegexOptions.None,
            TimeSpan.FromSeconds(5));

        Assert.True(disclosure.Success, $"The menu rendered no disclosure:{Environment.NewLine}{html}");
        Assert.DoesNotContain("open", disclosure.Value, StringComparison.Ordinal);
        Assert.Contains(@"<summary class=""dt-nav__toggle""", html, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-nav--open", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(UserRole.Admin, "deliveries", "deliveries")]
    [InlineData(UserRole.Admin, "notifications", "notifications")]
    [InlineData(UserRole.Admin, "deliveries?status=pending", "deliveries")]
    // Routing is case-insensitive and a trailing slash routes, so both must mark the board.
    [InlineData(UserRole.Admin, "Deliveries", "deliveries")]
    [InlineData(UserRole.Admin, "deliveries/", "deliveries")]
    // A delivery's details page sits under the board and marks it.
    [InlineData(UserRole.Dispatcher, "deliveries/42", "deliveries")]
    [InlineData(UserRole.Dispatcher, "dashboard", "dashboard")]
    [InlineData(UserRole.Driver, "my-deliveries", "my-deliveries")]
    [InlineData(UserRole.Client, "reviews", "reviews")]
    public async Task One_destination_and_only_one_is_marked_as_the_one_the_caller_is_on(
        UserRole role,
        string path,
        string expected)
    {
        // The menu computes aria-current itself. Failure modes: every link matching, none matching (a leading slash),
        // or a query string unmarking the board.
        var html = await ShellCaller.RenderAsync<NavMenu>(role, path: path);

        // Only destinations use "page"; the language switcher uses "true".
        var marked = Regex.Matches(
            html,
            @"<a\b(?<attributes>[^>]*aria-current=""page""[^>]*)>",
            RegexOptions.None,
            TimeSpan.FromSeconds(5));

        var only = Assert.Single(marked);

        var href = Regex.Match(
            only.Groups["attributes"].Value,
            @"href=""(?<href>[^""]*)""",
            RegexOptions.None,
            TimeSpan.FromSeconds(5));

        Assert.True(
            href.Success,
            $"The marked destination carries no href at all: {only.Value}");

        Assert.Equal(expected, href.Groups["href"].Value);
    }

    [Fact]
    public async Task No_destination_is_marked_on_the_landing_page()
    {
        var html = await ShellCaller.RenderAsync<NavMenu>(UserRole.Admin);

        Assert.DoesNotContain(@"aria-current=""page""", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_menu_follows_the_caller_to_the_screen_they_navigate_to()
    {
        // Navigating under an already-rendered menu proves the LocationChanged subscription: both the mark and
        // the language switcher's return URL must follow.
        var html = await ShellCaller.RenderAfterNavigatingAsync<NavMenu>(
            UserRole.Admin,
            from: "/deliveries",
            to: "/notifications");

        var marked = Regex.Match(
            html,
            @"<a\b[^>]*aria-current=""page""[^>]*>",
            RegexOptions.None,
            TimeSpan.FromSeconds(5));

        Assert.True(marked.Success, $"No destination is marked after the navigation:{Environment.NewLine}{html}");
        Assert.Contains(@"href=""notifications""", marked.Value, StringComparison.Ordinal);

        Assert.Contains(
            @"name=""returnUrl"" value=""/notifications""",
            html,
            StringComparison.Ordinal);

        // The disclosure's open state lives in the browser; the changing @key is what makes Blazor replace, and so close, it.
        Assert.Contains(
            @"<details class=""dt-nav__disclosure"" @key=""here"">",
            SharedMarkup.ReadComponent("Layout", "NavMenu.razor"),
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(UserRole.Admin)]
    [InlineData(UserRole.Dispatcher)]
    [InlineData(UserRole.Driver)]
    [InlineData(UserRole.Client)]
    public async Task The_landing_page_points_a_signed_in_caller_at_their_own_landing_route(UserRole role)
    {
        // Against LandingRoute's own answer, so it survives a role gaining a dashboard.
        var html = await ShellCaller.RenderAsync<HomePage>(role);
        var links = Hrefs(html);

        Assert.Contains(LandingRoute.For(role), links);
        Assert.DoesNotContain("sign-in", links);
        Assert.DoesNotContain("register", links);
    }

    [Fact]
    public async Task The_landing_page_offers_an_anonymous_visitor_both_entry_points_with_icons()
    {
        var html = await ShellCaller.RenderAsync<HomePage>(role: null);
        var links = Hrefs(html);

        Assert.Contains("sign-in", links);
        Assert.Contains("register", links);

        foreach (var target in new[] { "sign-in", "register" })
        {
            var cta = Regex.Match(
                html,
                $"<a[^>]*href=\"{target}\"[^>]*>(?<body>.*?)</a>",
                RegexOptions.Singleline,
                TimeSpan.FromSeconds(5));

            Assert.True(cta.Success, $"The landing page has no link to '{target}'.");
            Assert.Contains("<svg", cta.Groups["body"].Value, StringComparison.Ordinal);

            var text = SharedMarkup.TextOf(cta.Groups["body"].Value);

            Assert.True(SharedMarkup.IsUkrainian(text), $"The '{target}' action reads '{text}'.");
        }
    }

    private static string[] Hrefs(string html) =>
    [
        .. Regex.Matches(html, "href=\"(?<href>[^\"]*)\"", RegexOptions.None, TimeSpan.FromSeconds(5))
            .Select(match => match.Groups["href"].Value),
    ];

    [Fact]
    public void The_navigation_collapses_behind_a_disclosure_that_needs_no_circuit()
    {
        // A <details> disclosure: an onclick handler is never wired on [ExcludeFromInteractiveRouting] pages.
        // A handler or checkbox reappearing here is that failure returning.
        var menu = SharedMarkup.ReadComponent("Layout", "NavMenu.razor");
        var stylesheet = SharedMarkup.ReadComponent("Layout", "NavMenu.razor.css");

        // Razor comments are stripped: prose naming a mechanism is not the mechanism.
        var markup = Regex.Replace(
            menu,
            @"@\*.*?\*@",
            " ",
            RegexOptions.Singleline,
            TimeSpan.FromSeconds(5));

        Assert.Contains(@"<details class=""dt-nav__disclosure""", menu, StringComparison.Ordinal);
        Assert.Contains(@"<summary class=""dt-nav__toggle"">", menu, StringComparison.Ordinal);
        Assert.Contains(@"<Icon Name=""IconName.Menu"" />", menu, StringComparison.Ordinal);
        Assert.Contains(@"@Localizer[""Menu""]", menu, StringComparison.Ordinal);

        Assert.DoesNotContain(@"type=""checkbox""", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("@onclick", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-nav--open", markup, StringComparison.Ordinal);

        var bars = Regex.Matches(
            stylesheet,
            @"linear-gradient\(currentColor, currentColor\)",
            RegexOptions.None,
            TimeSpan.FromSeconds(5));

        Assert.Empty(bars);
        Assert.DoesNotContain("url(", stylesheet, StringComparison.Ordinal);
        Assert.DoesNotContain("M4 7h22M4 15h22M4 23h22", stylesheet, StringComparison.Ordinal);
    }

    [Fact]
    public void The_shell_is_a_grid_and_its_phone_rules_are_inside_the_phone_media_query()
    {
        // Phone rules must stay inside the media query: lifted out, they hide the desktop sidebar with no other test noticing.
        // dt-main's min-width: 0 keeps wide tables scrolling inside their box instead of stretching the shell.
        var theme = File.ReadAllText(Path.Combine(
            RepositoryLayout.ProjectDirectory("DriveTrack.Web"), "Styles", "_theme.scss"));

        var phone = PhoneRules(theme);
        var everywhere = theme.Replace(phone, string.Empty, StringComparison.Ordinal);

        Assert.Contains("grid-template-columns: 1fr;", phone, StringComparison.Ordinal);
        Assert.Contains("grid-template-rows: auto 1fr;", phone, StringComparison.Ordinal);
        Assert.Contains(".dt-nav__disclosure[open] ~ .dt-nav__links", phone, StringComparison.Ordinal);
        Assert.Contains(".dt-nav__disclosure[open] ~ .dt-nav__foot", phone, StringComparison.Ordinal);

        Assert.DoesNotContain("grid-template-columns: 1fr;", everywhere, StringComparison.Ordinal);
        Assert.DoesNotContain(".dt-nav__disclosure[open]", everywhere, StringComparison.Ordinal);
        Assert.DoesNotContain(".dt-nav__links,\n    .dt-nav__foot,\n    .dt-nav__spacer", everywhere, StringComparison.Ordinal);

        Assert.Contains(".dt-nav__disclosure {\n    display: none;\n}", everywhere, StringComparison.Ordinal);

        Assert.Contains(
            "grid-template-columns: var(--dt-nav-width) 1fr;",
            everywhere,
            StringComparison.Ordinal);
        Assert.Contains("min-width: 0;", everywhere, StringComparison.Ordinal);
    }

    // Matched on the Sass expression rather than 640.98px, so inlining the figure would fail.
    private static string PhoneRules(string theme)
    {
        const string Query = "@media (max-width: $dt-breakpoint-phone-max)";

        var start = theme.IndexOf(Query, StringComparison.Ordinal);

        Assert.True(start >= 0, $"_theme.scss has no '{Query}' block.");

        var open = theme.IndexOf('{', start);
        var depth = 0;

        for (var index = open; index < theme.Length; index++)
        {
            if (theme[index] == '{')
            {
                depth++;
            }
            else if (theme[index] == '}' && --depth == 0)
            {
                return theme[start..(index + 1)];
            }
        }

        Assert.Fail($"The '{Query}' block is never closed.");

        return string.Empty;
    }
}
