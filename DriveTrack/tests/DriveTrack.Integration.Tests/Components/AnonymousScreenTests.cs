using System.Net;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using DriveTrack.Application.Accounts.Authentication;
using DriveTrack.Integration.Tests.Persistence;
using DriveTrack.Integration.Tests.Support;

namespace DriveTrack.Integration.Tests.Components;

/// <summary>
/// Rendered over HTTP: these screens are [ExcludeFromInteractiveRouting] and their EditForms need
/// the form mapping context only the real endpoint provides.
/// </summary>
public class AnonymousScreenTests(PostgresFixture postgres)
{
    private static readonly Regex CardTag = new(
        @"<DtCard\b(?<attributes>[^>]*)>",
        RegexOptions.None,
        TimeSpan.FromSeconds(5));

    public static TheoryData<string, string, string, string> Rendered() => new()
    {
        { "/sign-in", "dt-sign-in-panel", "dt-sign-in-submit", "/register" },
        { "/register", "dt-register-panel", "dt-register-submit", "/sign-in" },
    };

    public static TheoryData<string, string, string> Sources() => new()
    {
        { "SignIn", "dt-sign-in-panel", "dt-sign-in-submit" },
        { "Register", "dt-register-panel", "dt-register-submit" },
    };

    public static TheoryData<string, string, string> Stylesheets() => new()
    {
        { "SignIn", "dt-sign-in-panel", "26.25rem" },
        { "Register", "dt-register-panel", "32.5rem" },
    };

    public static TheoryData<string, string, string, string, string, string, string> Copy() => new()
    {
        {
            "/sign-in", "uk-UA", "Вхід", "Увійдіть у свій обліковий запис DriveTrack.",
            "Ще не маєте облікового запису?", "Зареєструватися", "Увійти"
        },
        {
            "/sign-in", "en-US", "Sign in", "Sign in to your DriveTrack account.",
            "No account yet?", "Sign up", "Sign in"
        },
        {
            "/register", "uk-UA", "Створення облікового запису", "Заповніть свої дані, щоб почати користуватися DriveTrack.",
            "Уже маєте обліковий запис?", "Увійти", "Створити акаунт"
        },
        {
            "/register", "en-US", "Create an account", "Fill in your details to start using DriveTrack.",
            "Already have an account?", "Sign in", "Create account"
        },
    };

    // Per box rather than counted: the plausible wrong token (current-password on registration)
    // would satisfy any count.
    public static TheoryData<string, string, string> AutocompleteTokens() => new()
    {
        { "/sign-in", "sign-in-email", "username" },
        { "/sign-in", "sign-in-password", "current-password" },
        { "/register", "register-first-name", "given-name" },
        { "/register", "register-last-name", "family-name" },
        { "/register", "register-email", "email" },
        { "/register", "register-phone", "tel" },
        { "/register", "register-password", "new-password" },
        { "/register", "register-password-confirmation", "new-password" },
    };

    [Theory]
    [MemberData(nameof(Rendered))]
    public async Task The_screen_renders_anonymously_as_one_heading_inside_a_titleless_card(
        string route,
        string wrapper,
        string submit,
        string sibling)
    {
        var html = await RenderAsync(route);

        // `FocusOnNavigate Selector="h1"` lands on the first <h1>, so there must be exactly one.
        Assert.Equal(1, SharedMarkup.Occurrences(html, "<h1"));

        // A misplaced </div> would satisfy a plain Contains while bounding nothing.
        var panel = PhoneLayoutTests.BodyOf(html, wrapper);
        var card = PhoneLayoutTests.BodyOf(panel, "dt-card__body");

        var heading = card.IndexOf("<h1", StringComparison.Ordinal);
        var subtitle = card.IndexOf("dt-auth-panel__subtitle", StringComparison.Ordinal);
        var form = card.IndexOf("<form", StringComparison.Ordinal);

        Assert.True(heading >= 0, $"The card on {route} holds no heading.");
        Assert.True(heading < subtitle, $"The subtitle on {route} is not under the heading.");
        Assert.True(subtitle < form, $"The form on {route} is not under the subtitle.");
        Assert.Contains(
            "dt-muted",
            Regex.Match(card, @"<p\b[^>]*\bdt-auth-panel__subtitle\b[^>]*>", RegexOptions.None, TimeSpan.FromSeconds(5)).Value,
            StringComparison.Ordinal);
        Assert.DoesNotContain("dt-page-head", html, StringComparison.Ordinal);

        Assert.DoesNotContain("<svg", SharedMarkup.ElementWithClass(card, "h1", "dt-type-h1"), StringComparison.Ordinal);

        Assert.DoesNotContain("dt-card__head", panel, StringComparison.Ordinal);

        Assert.True(
            card.IndexOf($@"href=""{sibling}""", StringComparison.Ordinal) > card.IndexOf("</form>", StringComparison.Ordinal),
            $"The way from {route} to {sibling} is not in the card under the form.");

        var button = SharedMarkup.ElementWithClass(html, "button", submit);

        Assert.Contains("<svg", button, StringComparison.Ordinal);
        Assert.True(
            SharedMarkup.IsUkrainian(SharedMarkup.TextOf(WebUtility.HtmlDecode(button))),
            $"The submit on {route} renders a glyph and no word.");
    }

    [Theory]
    [InlineData("/sign-in")]
    [InlineData("/register")]
    public async Task The_screen_stands_in_its_own_frame_with_no_sidebar(string route)
    {
        var html = await RenderAsync(route);

        Assert.DoesNotContain("dt-shell", html, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"<nav\b[^>]*\bdt-nav\b", html);

        var header = SharedMarkup.ElementWithClass(html, "header", "dt-auth-header");

        Assert.Matches(@"<a\b[^>]*\bdt-auth-brand\b[^>]*href=""/""", header);
        Assert.Contains("dt-nav__mark", header, StringComparison.Ordinal);
        Assert.Contains(@"popovertarget=""dt-landing-language-menu""", header, StringComparison.Ordinal);

        Assert.Contains($@"name=""returnUrl"" value=""{route}""", header, StringComparison.Ordinal);
        Assert.Contains(@"action=""/set-culture""", header, StringComparison.Ordinal);
        Assert.Contains("__RequestVerificationToken", header, StringComparison.Ordinal);

        Assert.DoesNotContain("<select", html, StringComparison.Ordinal);

        Assert.Equal(1, SharedMarkup.Occurrences(html, @"id=""blazor-error-ui"""));

        Assert.Contains("dt-auth-panel", SharedMarkup.ElementWithClass(html, "main", "dt-auth-main"), StringComparison.Ordinal);
    }

    [Fact]
    public void The_frame_nests_in_the_landing_layout_rather_than_copying_it()
    {
        var layout = SharedMarkup.ReadComponent("Layout", "AuthLayout.razor");
        var markup = Regex.Replace(layout, @"@\*.*?\*@", string.Empty, RegexOptions.Singleline, TimeSpan.FromSeconds(5));

        Assert.Contains("@layout LandingLayout", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("SessionExpiryBoundary", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("DtConnectionDock", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("NavMenu", markup, StringComparison.Ordinal);

        Assert.Contains(@"<DtLanguageMenu ReturnUrl=""@ReturnUrl"" />", markup, StringComparison.Ordinal);
        Assert.Contains(@"<DtLanguageMenu ReturnUrl=""/"" />", SharedMarkup.ReadComponent("Pages", "HomePage.razor"), StringComparison.Ordinal);
        Assert.DoesNotContain(
            ".dt-landing-menu",
            WithoutComments(SharedMarkup.ReadComponent("Pages", "HomePage.razor.css")),
            StringComparison.Ordinal);
        Assert.Contains(".dt-landing-menu-button", Theme(), StringComparison.Ordinal);

        var css = WithoutComments(SharedMarkup.ReadComponent("Layout", "AuthLayout.razor.css"));

        Assert.Matches(@"\.dt-auth-headrow\s*\{[^}]*min-height:\s*4\.5rem", css);
        Assert.Matches(
            @"\.dt-auth-main\s*\{[^}]*align-items:\s*center;[^}]*justify-content:\s*center;[^}]*padding:\s*var\(--dt-space-6\) var\(--dt-space-4\)",
            css);

        var phone = css[css.IndexOf("@media (max-width: 640.98px)", StringComparison.Ordinal)..];

        Assert.Matches(@"\.dt-auth-headrow\s*\{[^}]*flex-wrap:\s*wrap;", phone);
        Assert.Matches(@"\.dt-auth-headrow\s*\{[^}]*padding:\s*0;", phone);
    }

    [Fact]
    public void The_panel_is_drawn_as_the_artboards_draw_it()
    {
        var theme = Theme();

        Assert.Matches(@"\.dt-auth-panel \.dt-card__body\s*\{[^}]*padding:\s*var\(--dt-space-6\)", theme);

        Assert.Matches(
            @"\.dt-auth-panel form\s*\{[^}]*gap:\s*var\(--dt-space-4\);[^}]*margin-top:\s*var\(--dt-space-5\)",
            theme);

        Assert.Matches(
            @"\.dt-auth-panel \.form-control,\s*\.dt-auth-panel \.dt-check,\s*\.dt-auth-panel \.btn\s*\{[^}]*min-height:\s*var\(--dt-touch-target\)",
            theme);
        Assert.Matches(@"\.dt-auth-panel \.btn\s*\{[^}]*width:\s*100%", theme);

        Assert.Matches(@"\.dt-auth-panel \.dt-check\s*\{[^}]*align-self:\s*flex-start", theme);

        Assert.Matches(
            @"\.dt-auth-panel__switch\s*\{[^}]*margin:\s*var\(--dt-space-5\) 0 0;[^}]*text-align:\s*center",
            theme);

        // Not `.dt-cols`: two 14rem columns plus the gap do not fit the 28.5rem card body.
        Assert.Matches(
            @"\.dt-auth-panel__names\s*\{[^}]*grid-template-columns:\s*repeat\(auto-fit,\s*minmax\(min\(12rem,\s*100%\),\s*1fr\)\)",
            theme);
    }

    [Fact]
    public async Task First_and_last_name_share_one_row_and_the_placeholder_is_a_number_the_validator_accepts()
    {
        var html = await RenderAsync("/register");

        var row = PhoneLayoutTests.BodyOf(html, "dt-auth-panel__names");

        Assert.Contains(@"id=""register-first-name""", row, StringComparison.Ordinal);
        Assert.Contains(@"id=""register-last-name""", row, StringComparison.Ordinal);
        Assert.DoesNotContain(@"id=""register-email""", row, StringComparison.Ordinal);

        // The artboard's example has spaces, which the validator refuses.
        var phone = Box(html, "register-phone");
        var placeholder = Regex.Match(phone, @"placeholder=""(?<value>[^""]*)""", RegexOptions.None, TimeSpan.FromSeconds(5));

        Assert.True(placeholder.Success, "The phone box carries no placeholder.");
        Assert.Equal(
            Catalogue("UiText.resx", "PhoneNumberPlaceholder"),
            WebUtility.HtmlDecode(placeholder.Groups["value"].Value));

        Assert.Matches(RegisterClientCommandValidator.PhoneNumberPattern, Catalogue("UiText.resx", "PhoneNumberPlaceholder"));
        Assert.Matches(RegisterClientCommandValidator.PhoneNumberPattern, Catalogue("UiText.en.resx", "PhoneNumberPlaceholder"));

        Assert.Contains(@"type=""tel""", phone, StringComparison.Ordinal);

        var described = Regex.Match(phone, @"aria-describedby=""(?<id>[^""]+)""", RegexOptions.None, TimeSpan.FromSeconds(5));

        Assert.True(described.Success, "The phone box names nothing that describes it.");

        var hint = Regex.Match(
            html,
            @"<(?<tag>\w+)\b[^>]*\bid=""" + Regex.Escape(described.Groups["id"].Value) + @"""[^>]*>(?<body>.*?)</\k<tag>>",
            RegexOptions.Singleline,
            TimeSpan.FromSeconds(5));

        Assert.True(hint.Success, $"No element carries the id '{described.Groups["id"].Value}'.");
        Assert.Equal(Catalogue("UiText.resx", "PhoneNumberHint"), Text(hint.Groups["body"].Value));
    }

    [Theory]
    [InlineData("/sign-in")]
    [InlineData("/register")]
    public async Task No_box_invites_a_browser_bubble_in_front_of_the_servers_field_errors(string route)
    {
        var html = await RenderAsync(route);

        foreach (Match box in Regex.Matches(html, @"<input\b[^>]*>", RegexOptions.None, TimeSpan.FromSeconds(5)))
        {
            Assert.DoesNotMatch(@"\brequired\b", box.Value);
            Assert.DoesNotContain(@"type=""email""", box.Value, StringComparison.Ordinal);
        }
    }

    [Theory]
    [MemberData(nameof(Copy))]
    public async Task The_screen_reads_as_the_artboard_does_in_each_language(
        string route,
        string culture,
        string title,
        string subtitle,
        string otherFormSentence,
        string otherFormLink,
        string submit)
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var factory = await ApiFactory.CreateAsync(
            postgres.ConnectionString, cancellationToken, useProbeAuthentication: false);

        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
        });

        var opening = await client.GetStringAsync(new Uri(route, UriKind.Relative), cancellationToken);
        var token = Regex.Match(
            SharedMarkup.ElementWithClass(opening, "header", "dt-auth-header"),
            @"name=""__RequestVerificationToken""[^>]*value=""([^""]+)""",
            RegexOptions.None,
            TimeSpan.FromSeconds(5));

        Assert.True(token.Success, $"The language menu on {route} carries no antiforgery token.");

        using var form = new FormUrlEncodedContent(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["culture"] = culture,
            ["returnUrl"] = route,
            ["__RequestVerificationToken"] = token.Groups[1].Value,
        });

        using var switched = await client.PostAsync(new Uri("/set-culture", UriKind.Relative), form, cancellationToken);

        Assert.Equal(HttpStatusCode.Redirect, switched.StatusCode);
        Assert.Equal(route, switched.Headers.Location?.OriginalString);

        var html = await client.GetStringAsync(new Uri(route, UriKind.Relative), cancellationToken);

        Assert.Equal(title, Text(SharedMarkup.ElementWithClass(html, "h1", "dt-type-h1")));
        Assert.Equal(subtitle, Text(SharedMarkup.ElementWithClass(html, "p", "dt-auth-panel__subtitle")));
        Assert.Equal(title, Text(SharedMarkup.ElementWithClass(html, "title", string.Empty)));

        var way = SharedMarkup.ElementWithClass(html, "p", "dt-auth-panel__switch");

        Assert.Equal(otherFormSentence + " " + otherFormLink, Text(way));
        Assert.Equal(otherFormLink, Text(SharedMarkup.ElementWithClass(way, "a", string.Empty)));

        var button = SharedMarkup.ElementWithClass(html, "button", "dt-" + route.TrimStart('/') + "-submit");

        Assert.Equal(submit, Text(button));
    }

    [Theory]
    [MemberData(nameof(AutocompleteTokens))]
    public async Task Every_box_on_the_anonymous_forms_names_what_a_password_manager_should_fill_it_with(
        string route,
        string id,
        string token)
    {
        var html = await RenderAsync(route);

        Assert.Contains($@"autocomplete=""{token}""", Box(html, id), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_refused_post_renders_its_refusal_inside_the_panel_it_is_about()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var factory = await ApiFactory.CreateAsync(
            postgres.ConnectionString, cancellationToken, useProbeAuthentication: false);

        // Must not say which box was wrong, or it would help an attacker.
        var refusedSignIn = await PostAsync(
            factory,
            "/sign-in",
            "signIn",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["Form.Email"] = "nobody@drivetrack.test",
                ["Form.Password"] = "Wrong-Passw0rd",
            },
            cancellationToken);

        var signInCard = PhoneLayoutTests.BodyOf(
            PhoneLayoutTests.BodyOf(refusedSignIn, "dt-sign-in-panel"),
            "dt-card__body");

        var banner = signInCard.IndexOf("dt-banner__body", StringComparison.Ordinal);

        Assert.True(banner > signInCard.IndexOf("dt-auth-panel__subtitle", StringComparison.Ordinal), "The banner is not under the subtitle.");
        Assert.True(banner < signInCard.IndexOf("<form", StringComparison.Ordinal), "The banner is not above the form.");

        Assert.DoesNotContain("value=", Box(refusedSignIn, "sign-in-password"), StringComparison.Ordinal);

        var refusedRegistration = await PostAsync(
            factory,
            "/register",
            "register",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["Form.FirstName"] = "Олена",
                ["Form.LastName"] = "Петренко",
                ["Form.Email"] = Guid.NewGuid().ToString("N")[..12] + "@drivetrack.test",
                ["Form.PhoneNumber"] = "+380441234567",
                ["Form.Password"] = "Passw0rd-Test",
                ["Form.PasswordConfirmation"] = "Something-Else-1",
            },
            cancellationToken);

        var registerCard = PhoneLayoutTests.BodyOf(
            PhoneLayoutTests.BodyOf(refusedRegistration, "dt-register-panel"),
            "dt-card__body");

        Assert.Contains("dt-field-error", registerCard, StringComparison.Ordinal);

        Assert.DoesNotContain("value=", Box(refusedRegistration, "register-password"), StringComparison.Ordinal);
        Assert.DoesNotContain("value=", Box(refusedRegistration, "register-password-confirmation"), StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Sources))]
    public void The_screen_stays_statically_rendered_with_a_hooked_submit(
        string file,
        string wrapper,
        string submit)
    {
        var screen = SharedMarkup.ReadComponent("Pages", "Accounts", file + "Page.razor");

        // SubmitGuardTests exempts these files by this attribute; without it they become interactive
        // screens with unguarded submits.
        Assert.Contains("@attribute [ExcludeFromInteractiveRouting]", screen, StringComparison.Ordinal);
        Assert.Contains("@attribute [AllowAnonymous]", screen, StringComparison.Ordinal);
        Assert.Contains("@layout AuthLayout", screen, StringComparison.Ordinal);

        Assert.Matches(
            new Regex(
                @"<button\b[^>]*\b" + Regex.Escape(submit) + @"\b[^>]*type=""submit""",
                RegexOptions.Singleline,
                TimeSpan.FromSeconds(5)),
            screen);

        // Asserted as no `Title`, not exact `<DtCard>`, so a later hook attribute is still allowed.
        var card = CardTag.Match(screen);

        Assert.True(card.Success, $"{file}.razor calls no DtCard.");
        Assert.DoesNotContain("Title", card.Groups["attributes"].Value, StringComparison.Ordinal);

        Assert.Contains(wrapper, screen, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Stylesheets))]
    public void The_panel_is_bounded_at_the_artboards_width(
        string file,
        string wrapper,
        string width)
    {
        var css = WithoutComments(SharedMarkup.ReadComponent("Pages", "Accounts", file + "Page.razor.css"));

        Assert.Matches(
            new Regex(
                @"\." + Regex.Escape(wrapper) + @"\s*\{[^}]*max-width:\s*" + Regex.Escape(width),
                RegexOptions.Singleline,
                TimeSpan.FromSeconds(5)),
            css);

        // No `::deep` onto DtCard's div. Read from declarations only, since the files explain this in prose.
        Assert.DoesNotContain("::deep", css, StringComparison.Ordinal);
    }

    private static string WithoutComments(string css) =>
        Regex.Replace(css, @"/\*.*?\*/", " ", RegexOptions.Singleline, TimeSpan.FromSeconds(5));

    private static string Theme() =>
        Regex.Replace(
            File.ReadAllText(Path.Combine(RepositoryLayout.ProjectDirectory("DriveTrack.Web"), "Styles", "_theme.scss")),
            @"//[^\n]*",
            " ",
            RegexOptions.None,
            TimeSpan.FromSeconds(5));

    private static string Catalogue(string fileName, string key) =>
        XDocument.Load(Path.Combine(RepositoryLayout.ProjectDirectory("DriveTrack.Web"), "Resources", fileName))
            .Root!
            .Elements("data")
            .Single(element => element.Attribute("name")?.Value == key)
            .Element("value")!
            .Value;

    private static string Box(string html, string id)
    {
        var box = Regex.Match(
            html,
            @"<input\b[^>]*\bid=""" + Regex.Escape(id) + @"""[^>]*>",
            RegexOptions.None,
            TimeSpan.FromSeconds(5));

        Assert.True(box.Success, $"The page renders no box with id '{id}'.");

        return box.Value;
    }

    private static string Text(string html) =>
        Regex.Replace(
            WebUtility.HtmlDecode(SharedMarkup.TextOf(html)),
            @"\s+",
            " ",
            RegexOptions.None,
            TimeSpan.FromSeconds(5)).Trim();

    // The real cookie scheme, or a host that hands every request a principal could not prove anonymity.
    private async Task<string> RenderAsync(string route)
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var factory = await ApiFactory.CreateAsync(
            postgres.ConnectionString, cancellationToken, useProbeAuthentication: false);

        using var client = factory.CreateClient();
        using var response = await client.GetAsync(new Uri(route, UriKind.Relative), cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return await response.Content.ReadAsStringAsync(cancellationToken);
    }

    private static async Task<string> PostAsync(
        ApiFactory factory,
        string route,
        string handler,
        IReadOnlyDictionary<string, string> fields,
        CancellationToken cancellationToken)
    {
        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false,
        });

        using var page = await client.GetAsync(new Uri(route, UriKind.Relative), cancellationToken);

        Assert.Equal(HttpStatusCode.OK, page.StatusCode);

        var html = await page.Content.ReadAsStringAsync(cancellationToken);

        var token = Regex.Match(
            html,
            @"name=""__RequestVerificationToken""[^>]*value=""([^""]+)""",
            RegexOptions.None,
            TimeSpan.FromSeconds(5));

        Assert.True(token.Success, $"{route} rendered no antiforgery token.");

        var cookies = page.Headers.TryGetValues("Set-Cookie", out var headers)
            ? string.Join("; ", headers.Select(value => value.Split(';')[0]))
            : string.Empty;

        using var form = new FormUrlEncodedContent(
            new Dictionary<string, string>(fields, StringComparer.Ordinal)
            {
                ["_handler"] = handler,
                ["__RequestVerificationToken"] = token.Groups[1].Value,
            });

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(route, UriKind.Relative))
        {
            Content = form,
        };

        if (cookies.Length > 0)
        {
            request.Headers.Add("Cookie", cookies);
        }

        using var response = await client.SendAsync(request, cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return await response.Content.ReadAsStringAsync(cancellationToken);
    }
}
