using System.Text.RegularExpressions;
using DriveTrack.Integration.Tests.Support;

namespace DriveTrack.Integration.Tests.Design;

// Visual (palette) declarations must resolve entirely to token references; layout figures are out of
// scope. _tokens.scss, where the literals live, and Styles/vendor/** are exempt.
public class DesignTokenTests
{
    // background-image is listed on its own because the rest of the background family is geometry.
    private static readonly string[] VisualProperties =
    [
        "color",
        "background",
        "background-color",
        "background-image",
        "box-shadow",
        "text-shadow",
        "outline",
        "fill",
        "stroke",
        "text-decoration",
        "text-decoration-color",
        "text-emphasis-color",
        "outline-color",
        "column-rule-color",
        "scrollbar-color",
        "filter",
        "backdrop-filter",
        "mask-image",
        "accent-color",
        "caret-color",
        "font-family",
        "font-size",
        "font-weight",
        "line-height",
        "gap",
        "row-gap",
        "column-gap",
    ];

    private static readonly string[] VisualPropertyFamilies = ["border", "padding", "margin"];

    // Mixed-case CSS-wide keywords, so the "a keyword is lowercase" rule stays simple.
    private static readonly HashSet<string> AllowedKeywords =
        new(StringComparer.Ordinal) { "currentColor", "currentcolor" };

    // A font stack may name only generic families; real families belong in _tokens.scss.
    private static readonly HashSet<string> GenericFontFamilies = new(StringComparer.Ordinal)
    {
        "serif", "sans-serif", "monospace", "cursive", "fantasy", "system-ui",
        "ui-serif", "ui-sans-serif", "ui-monospace", "ui-rounded", "math", "emoji", "fangsong",
    };

    // So a vendor prefix cannot sidestep the rule.
    private static readonly Regex VendorPrefix = new(
        @"^-(?:webkit|moz|ms|o)-",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    // Proportions and angles are geometry; this lets a tokenized linear-gradient(180deg, ...) through.
    private static readonly Regex Proportion = new(
        @"^-?\d+(?:\.\d+)?(?:%|deg|grad|rad|turn)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    // transparent and currentColor are absent on purpose: they name no palette value.
    private static readonly HashSet<string> NamedColours = new(
        """
        aliceblue antiquewhite aqua aquamarine azure beige bisque black blanchedalmond blue
        blueviolet brown burlywood cadetblue chartreuse chocolate coral cornflowerblue cornsilk
        crimson cyan darkblue darkcyan darkgoldenrod darkgray darkgreen darkgrey darkkhaki
        darkmagenta darkolivegreen darkorange darkorchid darkred darksalmon darkseagreen
        darkslateblue darkslategray darkslategrey darkturquoise darkviolet deeppink deepskyblue
        dimgray dimgrey dodgerblue firebrick floralwhite forestgreen fuchsia gainsboro ghostwhite
        gold goldenrod gray green greenyellow grey honeydew hotpink indianred indigo ivory khaki
        lavender lavenderblush lawngreen lemonchiffon lightblue lightcoral lightcyan
        lightgoldenrodyellow lightgray lightgreen lightgrey lightpink lightsalmon lightseagreen
        lightskyblue lightslategray lightslategrey lightsteelblue lightyellow lime limegreen linen
        magenta maroon mediumaquamarine mediumblue mediumorchid mediumpurple mediumseagreen
        mediumslateblue mediumspringgreen mediumturquoise mediumvioletred midnightblue mintcream
        mistyrose moccasin navajowhite navy oldlace olive olivedrab orange orangered orchid
        palegoldenrod palegreen paleturquoise palevioletred papayawhip peachpuff peru pink plum
        powderblue purple rebeccapurple red rosybrown royalblue saddlebrown salmon sandybrown
        seagreen seashell sienna silver skyblue slateblue slategray slategrey snow springgreen
        steelblue tan teal thistle tomato turquoise violet wheat white whitesmoke yellow
        yellowgreen
        """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries),
        StringComparer.Ordinal);

    // The value excludes '{', so a selector followed by its own block can never complete a match.
    private static readonly Regex DeclarationPattern = new(
        @"(?<name>[-$A-Za-z][-$A-Za-z0-9]*)\s*:\s*(?<value>(?:[^;{}]|#\{[^}]*\})*)[;}]",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly Regex InlineStylePattern = new(
        @"style\s*=\s*(?:""(?<value>[^""]*)""|'(?<value>[^']*)')",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase,
        TimeSpan.FromSeconds(5));

    private static readonly Regex BlockComment = new(
        @"/\*.*?\*/",
        RegexOptions.Compiled | RegexOptions.Singleline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    // Safe to run unanchored because Preprocess removes url() first, taking any http:// with it.
    private static readonly Regex LineComment = new(
        @"//[^\r\n]*",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    // The semicolons and encoded colours inside an inline SVG would otherwise read as declarations.
    private static readonly Regex UrlReference = new(
        @"url\((?:[^()]|\([^()]*\))*\)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly Regex VarReference = new(
        @"var\(\s*--[^()]*\)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    // Only the var() form, so the --dt-#{$name} declarations in _theme.scss are not read as uses.
    private static readonly Regex DesignTokenReference = new(
        @"var\(\s*--dt-(?<name>[a-z0-9-]+)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    // Anywhere, not only inside var(): a script reads a token through getPropertyValue("--dt-name").
    private static readonly Regex ScriptTokenReference = new(
        @"--dt-(?<name>[a-z0-9-]+)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly Regex SassVariable = new(
        @"\$[A-Za-z_][-A-Za-z0-9_]*",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly Regex Interpolation = new(
        @"#\{[^}]*\}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly Regex HexColour = new(
        @"#[0-9a-fA-F]{3,8}(?![0-9a-zA-Z])",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly Regex ColourFunction = new(
        @"\b(?:rgba?|hsla?|hwb|lab|lch|oklab|oklch|color|color-mix)\s*\(",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly Regex Keyword = new(
        @"^[a-z][a-z-]*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly Regex SvgPaintAttribute = new(
        @"\b(?:fill|stroke|stop-color|flood-color|lighting-color)\s*=\s*['""](?<value>[^'""]*)['""]",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    // Must stay empty (No_url_asset_carries_a_literal_colour); kept so adding an exemption is deliberate.
    private static readonly string[] RecordedUrlColourExemptions = [];

    // Families are named rather than matching a bare -info suffix, to avoid false positives.
    private static readonly Regex InfoVariant = new(
        @"\b(?:btn|btn-outline|alert|alert-link|text-bg|bg|border|text|link|list-group-item|table)-info\b",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly Regex SemanticVariable = new(
        @"^\s*\$dt-(?<name>[a-z0-9-]+)\s*:",
        RegexOptions.Compiled | RegexOptions.Multiline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly Regex TokenMapEntry = new(
        @"^\s*""(?<name>[a-z0-9-]+)""\s*:",
        RegexOptions.Compiled | RegexOptions.Multiline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    [Theory]
    [InlineData("color", "var(--dt-text-primary)", false)]
    [InlineData("background-color", "var(--bs-body-bg)", false)]
    [InlineData("padding", "$dt-space-3", false)]
    [InlineData("border-bottom", "var(--dt-border-width) solid var(--dt-border)", false)]
    [InlineData("border", "none", false)]
    [InlineData("margin", "0", false)]
    [InlineData("color", "inherit", false)]
    [InlineData("background", "transparent", false)]
    [InlineData("width", "100%", false)]
    [InlineData("height", "100vh", false)]
    [InlineData("z-index", "1000", false)]
    [InlineData("flex", "1", false)]
    [InlineData("background-size", "1.75rem", false)]
    [InlineData("background-position", "center", false)]
    [InlineData("background-image", "url(\"data:image/svg+xml,%3csvg fill='white'%3e%3c/svg%3e\")", false)]
    [InlineData("outline", "none", false)]
    [InlineData("background-color", "#f7f7f7", true)]
    [InlineData("background", "rgba(255, 255, 255, 0.1)", true)]
    [InlineData("color", "white", true)]
    [InlineData("background", "lightyellow", true)]
    [InlineData("padding", "1.1rem", true)]
    [InlineData("border-radius", "4px", true)]
    [InlineData("margin-left", "1.5rem", true)]
    [InlineData("font-family", "'Helvetica Neue', Arial", true)]
    [InlineData("font-size", "0.9rem", true)]
    [InlineData("font-weight", "600", true)]
    [InlineData("line-height", "1.5", true)]
    [InlineData("box-shadow", "0 3px 6px rgba(0, 0, 0, .3)", true)]
    [InlineData("background-image", "linear-gradient(180deg, rgb(5, 39, 103) 0%, #3a0647 70%)", true)]
    [InlineData("outline", "1px solid #26b050", true)]
    public void A_declaration_is_classified_as_the_matrix_specifies(
        string property,
        string value,
        bool isOffender)
    {
        var reason = Offence(property, value);

        Assert.Equal(isOffender, reason is not null);
    }

    [Fact]
    public void There_is_something_to_scan()
    {
        // Vacuity guard: the scan set is derived from directory layout.
        Assert.NotEmpty(MarkupFiles());
        Assert.NotEmpty(ScopedStylesheets());
        Assert.NotEmpty(ProjectStylesheets());
    }

    [Fact]
    public void No_component_or_project_stylesheet_declares_a_literal_visual_value()
    {
        var offenders = new List<string>();

        foreach (var path in ScopedStylesheets().Concat(ProjectStylesheets()))
        {
            var source = File.ReadAllText(path);

            // The bridge assigns Sass variables, not CSS properties, so every declaration in it counts as visual.
            var isBridge = string.Equals(
                Path.GetFileName(path), "_bootstrap-bridge.scss", StringComparison.Ordinal);

            foreach (var offence in UrlAssetOffences(source))
            {
                offenders.Add($"{Path.GetFileName(path)}: {offence}");
            }

            foreach (Match declaration in DeclarationPattern.Matches(Preprocess(source)))
            {
                Record(
                    offenders,
                    path,
                    declaration.Groups["name"].Value,
                    declaration.Groups["value"].Value,
                    isBridge);
            }
        }

        foreach (var path in MarkupFiles())
        {
            var source = File.ReadAllText(path);

            foreach (var offence in UrlAssetOffences(source).Concat(MarkupOffences(source)))
            {
                offenders.Add($"{Path.GetFileName(path)}: {offence}");
            }
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void No_url_asset_carries_a_literal_colour()
    {
        Assert.Empty(RecordedUrlColourExemptions);
    }

    [Fact]
    public void No_component_uses_the_info_variant()
    {
        var offenders = new List<string>();

        foreach (var path in MarkupFiles().Concat(ScopedStylesheets()))
        {
            foreach (Match use in InfoVariant.Matches(Preprocess(File.ReadAllText(path))))
            {
                offenders.Add($"{Path.GetFileName(path)}: {use.Value}");
            }
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void Every_semantic_token_variable_is_in_the_map()
    {
        var published = SemanticTokenNames().ToHashSet(StringComparer.Ordinal);

        var missing = SemanticTokenVariables()
            .Where(name => !published.Contains(name))
            .ToList();

        Assert.Empty(missing);
    }

    [Fact]
    public void Every_token_a_stylesheet_references_exists()
    {
        // The literal scan strips var(), so a misspelled --dt- name would otherwise pass unnoticed.
        var published = SemanticTokenNames().ToHashSet(StringComparer.Ordinal);
        var dangling = new List<string>();

        // Markup too, for inline style attributes; read through Preprocess so tokens named in comments do not count.
        foreach (var path in ScopedStylesheets().Concat(ProjectStylesheets()).Concat(MarkupFiles()))
        {
            var source = Preprocess(File.ReadAllText(path));

            foreach (Match reference in DesignTokenReference.Matches(source))
            {
                var name = reference.Groups["name"].Value;

                if (!published.Contains(name))
                {
                    dangling.Add($"{Path.GetFileName(path)}: --dt-{name}");
                }
            }
        }

        Assert.Empty(dangling);
    }

    [Fact]
    public void Every_token_a_script_references_exists()
    {
        var published = SemanticTokenNames().ToHashSet(StringComparer.Ordinal);
        var scripts = ComponentScripts();
        var dangling = new List<string>();

        // Vacuity guard: a glob that stopped matching would leave this green.
        Assert.NotEmpty(scripts);

        foreach (var path in scripts)
        {
            foreach (Match reference in ScriptTokenReference.Matches(File.ReadAllText(path)))
            {
                var name = reference.Groups["name"].Value;

                if (!published.Contains(name))
                {
                    dangling.Add($"{Path.GetFileName(path)}: --dt-{name}");
                }
            }
        }

        Assert.Empty(dangling);
    }

    // signature-ink is consumed only by the signature pad's canvas script, so no other check notices it
    // being repointed.
    [Fact]
    public void The_signature_pad_strokes_with_the_ink_the_palette_declares_for_it()
    {
        var module = File.ReadAllText(
            Path.Combine(WebProject, "Components", "Shared", "DesignSystem", "DtSignaturePad.razor.js"));

        Assert.Contains("--dt-signature-ink", module, StringComparison.Ordinal);
    }

    [Fact]
    public void An_inline_style_in_markup_is_scanned_like_a_stylesheet()
    {
        var offences = MarkupOffences("""<div class="page" style="color:#333">text</div>""");

        Assert.Contains(offences, offence => offence.Contains("color", StringComparison.Ordinal));
    }

    [Fact]
    public void The_theme_is_compiled_into_the_web_root()
    {
        var theme = new FileInfo(CompiledThemePath);

        Assert.True(theme.Exists, $"Expected the Sass build to produce '{CompiledThemePath}'.");
        Assert.True(theme.Length > 0, "The compiled theme is empty.");
    }

    [Theory]
    // Third column is Bootstrap's default: each pair proves the framework was themed before import rather
    // than overridden after.
    [InlineData("--bs-primary", "#0c6f62", "#0d6efd")]
    [InlineData("--bs-secondary", "#34404c", "#6c757d")]
    [InlineData("--bs-body-bg", "#f2f4f7", "#fff")]
    [InlineData("--bs-body-color", "#151d26", "#212529")]
    [InlineData("--bs-border-color", "#d2d9e0", "#dee2e6")]
    [InlineData("--bs-border-radius", "0.5rem", "0.375rem")]
    [InlineData("--bs-body-font-size", "0.875rem", "1rem")]
    [InlineData("--bs-body-font-family", "system-ui, -apple-system, \"Segoe UI\", Roboto, \"Helvetica Neue\", Arial, \"Noto Sans\", sans-serif", "\"Noto Sans\"")]
    public void A_bootstrap_custom_property_carries_the_token_value(
        string property,
        string tokenValue,
        string bootstrapDefault)
    {
        // A token equal to Bootstrap's default would prove nothing.
        Assert.NotEqual(bootstrapDefault, tokenValue, StringComparer.Ordinal);

        Assert.Equal(tokenValue, Declaration(CompiledTheme.Value, property));
    }

    [Theory]
    [InlineData("--dt-action-create")]
    [InlineData("--dt-action-edit")]
    [InlineData("--dt-action-destructive")]
    [InlineData("--dt-rating-favourable")]
    [InlineData("--dt-rating-neutral")]
    [InlineData("--dt-rating-unfavourable")]
    [InlineData("--dt-rating-unrated")]
    [InlineData("--dt-status-pending-text")]
    [InlineData("--dt-status-transit-text")]
    [InlineData("--dt-status-delivered-text")]
    [InlineData("--dt-status-failed-text")]
    [InlineData("--dt-signature-ink")]
    public void A_named_semantic_token_reaches_the_browser(string property)
    {
        Assert.False(
            string.IsNullOrWhiteSpace(Declaration(CompiledTheme.Value, property)),
            $"The compiled theme declares no '{property}'.");
    }

    [Theory]
    // Compared against the token's published value rather than a hex, so an inverted bridge mapping fails.
    [InlineData("btn-primary", "--dt-action-create")]
    [InlineData("btn-secondary", "--dt-action-edit")]
    [InlineData("btn-danger", "--dt-action-destructive")]
    public void A_button_variant_resolves_to_the_action_token_it_is_named_for(
        string variant,
        string token)
    {
        var css = CompiledTheme.Value;
        var role = Declaration(css, token);

        Assert.False(
            string.IsNullOrWhiteSpace(role),
            $"The compiled theme declares no '{token}'.");

        var rule = Regex.Match(
            css,
            @"\." + Regex.Escape(variant) + @"\s*\{(?<body>[^}]*)\}",
            RegexOptions.None,
            TimeSpan.FromSeconds(5));

        Assert.True(rule.Success, $"The compiled theme declares no '.{variant}' rule.");

        Assert.Equal(role, Declaration(rule.Groups["body"].Value, "--bs-btn-bg"));
    }

    [Fact]
    public void The_focus_ring_on_the_navigation_surface_is_the_on_dark_token()
    {
        // focus-ring is about 2.1:1 against nav-bg, under the 3:1 floor, so the nav needs focus-ring-on-dark.
        var theme = File.ReadAllText(Path.Combine(StylesDirectory, "_theme.scss"));

        var onDark = RuleBody(theme, @"\.dt-nav :focus-visible");
        var onPage = RuleBody(theme, @"\.form-control:focus");

        Assert.Contains("var(--dt-focus-ring-on-dark)", onDark, StringComparison.Ordinal);
        Assert.Contains("var(--dt-focus-ring)", onPage, StringComparison.Ordinal);
        Assert.DoesNotContain("var(--dt-focus-ring-on-dark)", onPage, StringComparison.Ordinal);
    }

    private static string RuleBody(string stylesheet, string selector)
    {
        var match = Regex.Match(
            stylesheet,
            selector + @"[^{}]*\{(?<body>[^}]*)\}",
            RegexOptions.Singleline,
            TimeSpan.FromSeconds(5));

        Assert.True(match.Success, $"No rule found for '{selector}'.");

        return match.Groups["body"].Value;
    }

    private static readonly string[] PublishedDimensions =
    [
        "control-height",
        "control-height-sm",
        "touch-target",
        "nav-width",
        "dialog-narrow",
        "dialog-wide",
        "map-height",
    ];

    [Fact]
    public void Every_class_the_theme_publishes_has_a_consumer()
    {
        var theme = Preprocess(File.ReadAllText(Path.Combine(StylesDirectory, "_theme.scss")));

        var published = Regex.Matches(
                theme,
                @"\.(?<name>dt-[a-z0-9-]+)",
                RegexOptions.None,
                TimeSpan.FromSeconds(5))
            .Select(match => match.Groups["name"].Value)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.NotEmpty(published);

        // Class names composed in C# count as consumers too.
        var consumers = string.Join(
            "\n",
            ProjectFiles()
                .Where(path => path.EndsWith(".razor", StringComparison.OrdinalIgnoreCase)
                    || path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                .Select(File.ReadAllText));

        var unconsumed = published
            .Where(name => !consumers.Contains(name, StringComparison.Ordinal))
            .ToArray();

        Assert.Empty(unconsumed);
    }

    [Fact]
    public void No_component_states_a_dimension_the_palette_publishes_as_a_literal()
    {
        var offenders = new List<string>();

        var tokens = File.ReadAllText(Path.Combine(StylesDirectory, "_tokens.scss"));

        foreach (var dimension in PublishedDimensions)
        {
            var declaration = Regex.Match(
                tokens,
                @"\$dt-" + Regex.Escape(dimension) + @"\s*:\s*(?<value>[^;]+);",
                RegexOptions.None,
                TimeSpan.FromSeconds(5));

            Assert.True(declaration.Success, $"_tokens.scss no longer declares $dt-{dimension}.");

            var figure = declaration.Groups["value"].Value.Trim();

            // Bounded on both sides so 2.75rem is not found inside 12.75rem.
            var literal = new Regex(
                @"(?<![\w.$-])" + Regex.Escape(figure) + @"(?![\w-])",
                RegexOptions.None,
                TimeSpan.FromSeconds(5));

            foreach (var path in ScopedStylesheets().Concat(ProjectStylesheets()))
            {
                if (literal.IsMatch(Preprocess(File.ReadAllText(path))))
                {
                    offenders.Add($"{Path.GetFileName(path)}: {figure} is $dt-{dimension}");
                }
            }
        }

        // z-index figures occur in too many honest places to search for, so a z-index must resolve to a step.
        foreach (var path in ScopedStylesheets().Concat(ProjectStylesheets()))
        {
            foreach (Match declaration in Regex.Matches(
                         Preprocess(File.ReadAllText(path)),
                         @"z-index\s*:\s*(?<value>[^;}]+)",
                         RegexOptions.None,
                         TimeSpan.FromSeconds(5)))
            {
                var value = declaration.Groups["value"].Value.Trim();

                if (value.Contains("var(--dt-z-", StringComparison.Ordinal))
                {
                    continue;
                }

                offenders.Add($"{Path.GetFileName(path)}: z-index: {value}");
            }
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void The_token_map_has_entries()
    {
        // Vacuity guard: the map is read by regex, so a formatting change could reduce it to nothing.
        Assert.NotEmpty(SemanticTokenNames());
    }

    [Fact]
    public void Every_semantic_token_is_published_as_a_custom_property()
    {
        // Scoped component CSS can reach the token layer only through a custom property.
        var missing = SemanticTokenNames()
            .Where(name => !CompiledTheme.Value.Contains($"--dt-{name}:", StringComparison.Ordinal))
            .ToList();

        Assert.Empty(missing);
    }

    [Fact]
    public void The_theme_ships_no_dark_colour_mode()
    {
        var css = CompiledTheme.Value;

        Assert.DoesNotContain("prefers-color-scheme", css, StringComparison.Ordinal);

        // Bootstrap always emits `.navbar[data-bs-theme=dark]` as a deprecated alias, not a colour-mode block.
        var navbarAlias = Occurrences(css, ".navbar[data-bs-theme=dark]");

        // Asserted first: the comparison below is also satisfied by two zeros.
        Assert.True(
            navbarAlias > 0,
            "The `.navbar[data-bs-theme=dark]` alias is gone, so the comparison below no "
                + "longer distinguishes it from a real dark colour-mode block.");

        Assert.Equal(Occurrences(css, "[data-bs-theme=dark]"), navbarAlias);
    }

    [Fact]
    public void The_shell_links_one_stylesheet_bundle_and_the_scoped_bundle()
    {
        var shell = File.ReadAllText(Path.Combine(WebProject, "Components", "App.razor"));
        var links = Regex.Matches(
            shell,
            @"<link\b[^>]*\brel\s*=\s*[""']?stylesheet\b[^>]*>",
            RegexOptions.IgnoreCase,
            TimeSpan.FromSeconds(5));

        Assert.Equal(2, links.Count);
        Assert.Contains(links, link => link.Value.Contains("css/app.css", StringComparison.Ordinal));
        Assert.Contains(links, link => link.Value.Contains("DriveTrack.Web.styles.css", StringComparison.Ordinal));
    }

    [Fact]
    public void Nothing_references_the_removed_scaffold_stylesheets()
    {
        var offenders = ProjectFiles()
            .Where(path =>
            {
                var text = File.ReadAllText(path);

                return text.Contains("lib/bootstrap/css", StringComparison.Ordinal)
                    || text.Contains(@"Assets[""app.css""]", StringComparison.Ordinal);
            })
            .Select(Path.GetFileName)
            .ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void The_scaffold_stylesheets_are_deleted_and_the_bootstrap_script_is_kept()
    {
        Assert.False(File.Exists(Path.Combine(WebProject, "wwwroot", "app.css")));
        Assert.False(Directory.Exists(Path.Combine(WebProject, "wwwroot", "lib", "bootstrap", "css")));

        Assert.True(File.Exists(BootstrapScriptPath));
    }

    [Fact]
    public void The_vendored_sass_and_the_shipped_script_are_the_same_bootstrap()
    {
        // The Sass and the script arrive by different routes, so the versions are pinned to each other.
        var sassBanner = File.ReadAllText(Path.Combine(
            StylesDirectory, "vendor", "bootstrap", "mixins", "_banner.scss"));

        // ReadBlock, not Read: a single Read may return fewer characters than asked for.
        using var reader = new StreamReader(BootstrapScriptPath);
        var scriptBanner = new char[512];
        var read = reader.ReadBlock(scriptBanner, 0, scriptBanner.Length);

        Assert.Equal("5.3.3", BootstrapVersion(sassBanner));
        Assert.Equal("5.3.3", BootstrapVersion(new string(scriptBanner, 0, read)));
    }

    private static string BootstrapVersion(string banner)
    {
        var match = Regex.Match(
            banner,
            @"Bootstrap[^\r\n]*?\bv(?<version>\d+\.\d+\.\d+)",
            RegexOptions.None,
            TimeSpan.FromSeconds(5));

        Assert.True(match.Success, $"No Bootstrap version banner found in: {banner.Trim()}");

        return match.Groups["version"].Value;
    }

    private static string? Offence(string property, string value, bool everyDeclarationIsVisual = false)
    {
        var declared = property.Trim();
        var isCustomProperty = declared.StartsWith("--", StringComparison.Ordinal);
        var name = declared.TrimStart('$');

        // Bridge declarations are Sass variables, and a custom property could launder a literal through var(),
        // so both are scanned regardless of name.
        if (!everyDeclarationIsVisual && !isCustomProperty && !IsVisual(name))
        {
            return null;
        }

        var remainder = StripReferences(value);

        if (ColourFunction.IsMatch(remainder))
        {
            return "colour function";
        }

        if (HexColour.IsMatch(remainder))
        {
            return "hex colour";
        }

        var isFontStack = name.EndsWith("font-family", StringComparison.Ordinal);

        foreach (var piece in remainder.Split(
                     [' ', '\t', '\r', '\n', ',', '/', '(', ')'],
                     StringSplitOptions.RemoveEmptyEntries))
        {
            if (piece is "0" or "-0" || AllowedKeywords.Contains(piece))
            {
                continue;
            }

            if (NamedColours.Contains(piece))
            {
                return "named colour";
            }

            if (Proportion.IsMatch(piece))
            {
                continue;
            }

            if (isFontStack && !GenericFontFamilies.Contains(piece))
            {
                return "font family";
            }

            if (!Keyword.IsMatch(piece))
            {
                return "literal value";
            }
        }

        return null;
    }

    private static bool IsVisual(string name)
    {
        name = VendorPrefix.Replace(name, string.Empty);

        return VisualProperties.Contains(name, StringComparer.Ordinal)
            || Array.Exists(
                VisualPropertyFamilies,
                family => string.Equals(name, family, StringComparison.Ordinal)
                    || name.StartsWith(family + "-", StringComparison.Ordinal));
    }

    // Read from the raw source: Preprocess strips url() and would carry these colours out of the scan.
    private static List<string> UrlAssetOffences(string source)
    {
        var offences = new List<string>();

        foreach (Match asset in UrlReference.Matches(source))
        {
            var text = Uri.UnescapeDataString(asset.Value);

            if (RecordedUrlColourExemptions.Any(
                    exempt => asset.Value.Contains(exempt, StringComparison.Ordinal)))
            {
                continue;
            }

            var reason = ColourFunction.IsMatch(text) ? "colour function"
                : HexColour.IsMatch(text) ? "hex colour"
                : SvgPaintAttribute.Matches(text)
                    .Select(paint => paint.Groups["value"].Value)
                    .FirstOrDefault(paint => NamedColours.Contains(paint)) is not null
                    ? "named colour"
                    : null;

            if (reason is not null)
            {
                offences.Add($"url() asset - {reason}");
            }
        }

        return offences;
    }

    private static string StripReferences(string value)
    {
        value = value.Replace("!important", " ", StringComparison.OrdinalIgnoreCase);
        value = UrlReference.Replace(value, " ");
        value = Interpolation.Replace(value, " ");
        value = SassVariable.Replace(value, " ");

        // A `var()` may carry a `var()` fallback, so the innermost is removed first and the
        // replacement is repeated until it stops changing anything.
        string previous;

        do
        {
            previous = value;
            value = VarReference.Replace(value, " ");
        }
        while (!string.Equals(previous, value, StringComparison.Ordinal));

        return value;
    }

    // Order matters: url() goes before // comments, so the http:// in a data URI is not read as one.
    private static string Preprocess(string source) =>
        LineComment.Replace(UrlReference.Replace(BlockComment.Replace(source, " "), " "), " ");

    private static void Record(
        List<string> offenders,
        string path,
        string property,
        string value,
        bool everyDeclarationIsVisual = false)
    {
        var reason = Offence(property, value, everyDeclarationIsVisual);

        if (reason is not null)
        {
            offenders.Add(
                $"{Path.GetFileName(path)}: {property.Trim()}: {Collapse(value)} - {reason}");
        }
    }

    private static List<string> MarkupOffences(string markup)
    {
        var offences = new List<string>();

        foreach (Match style in InlineStylePattern.Matches(Preprocess(markup)))
        {
            foreach (var part in style.Groups["value"].Value.Split(';'))
            {
                var separator = part.IndexOf(':', StringComparison.Ordinal);

                if (separator <= 0)
                {
                    continue;
                }

                var property = part[..separator];
                var value = part[(separator + 1)..];
                var reason = Offence(property, value);

                if (reason is not null)
                {
                    offences.Add($"{property.Trim()}: {Collapse(value)} - {reason}");
                }
            }
        }

        return offences;
    }

    private static string Collapse(string value) =>
        Regex.Replace(value.Trim(), @"\s+", " ", RegexOptions.None, TimeSpan.FromSeconds(5));

    private static int Occurrences(string haystack, string needle)
    {
        var count = 0;

        for (var index = haystack.IndexOf(needle, StringComparison.Ordinal);
             index >= 0;
             index = haystack.IndexOf(needle, index + needle.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    private static string Declaration(string css, string property)
    {
        var match = Regex.Match(
            css,
            Regex.Escape(property) + @"\s*:\s*(?<value>[^;}]*)",
            RegexOptions.None,
            TimeSpan.FromSeconds(5));

        return match.Success ? match.Groups["value"].Value.Trim() : string.Empty;
    }

    private static string WebProject => RepositoryLayout.ProjectDirectory("DriveTrack.Web");

    private static string StylesDirectory => Path.Combine(WebProject, "Styles");

    private static string CompiledThemePath =>
        Path.Combine(WebProject, "wwwroot", "css", "app.css");

    private static string BootstrapScriptPath =>
        Path.Combine(WebProject, "wwwroot", "lib", "bootstrap", "js", "bootstrap.bundle.min.js");

    // Existence checked here because a Lazy caches the exception it threw.
    private static readonly Lazy<string> CompiledTheme = new(() =>
    {
        Assert.True(
            File.Exists(CompiledThemePath),
            $"The compiled theme is missing from '{CompiledThemePath}'. It is generated by the "
                + "Sass step of the DriveTrack.Web build; run `dotnet build DriveTrack/DriveTrack.sln`.");

        return File.ReadAllText(CompiledThemePath);
    });

    // Filtered by suffix: on Windows a *.razor pattern also matches *.razor.css.
    private static string[] MarkupFiles() =>
        [.. ProjectFiles().Where(path => path.EndsWith(".razor", StringComparison.OrdinalIgnoreCase))];

    private static string[] ScopedStylesheets() =>
        [.. ProjectFiles().Where(path => path.EndsWith(".razor.css", StringComparison.OrdinalIgnoreCase))];

    private static string[] ComponentScripts() =>
        [.. ProjectFiles().Where(path => path.EndsWith(".razor.js", StringComparison.OrdinalIgnoreCase))];

    private static string[] ProjectStylesheets() =>
    [
        .. Directory.GetFiles(StylesDirectory, "*.scss", SearchOption.AllDirectories)
            .Where(path => !IsVendored(path))
            .Where(path => !string.Equals(
                Path.GetFileName(path), "_tokens.scss", StringComparison.Ordinal)),
    ];

    private static bool IsVendored(string path) =>
        path.Contains(
            $"{Path.DirectorySeparatorChar}vendor{Path.DirectorySeparatorChar}",
            StringComparison.Ordinal);

    // Components/Illustrations/ is exempt: illustrations draw in their own colours and are aria-hidden decoration.
    private static IEnumerable<string> ProjectFiles() =>
        Directory.EnumerateFiles(WebProject, "*", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(path => !IsVendored(path))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}wwwroot{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(path => !IsIllustration(path));

    private static bool IsIllustration(string path) =>
        path.Contains(
            $"{Path.DirectorySeparatorChar}Components{Path.DirectorySeparatorChar}Illustrations{Path.DirectorySeparatorChar}",
            StringComparison.Ordinal);

    // Everything after the "Semantics" divider and before the map: the two tiers are told apart by section.
    private static string[] SemanticTokenVariables()
    {
        var tokens = File.ReadAllText(Path.Combine(StylesDirectory, "_tokens.scss"));
        var semantics = tokens.IndexOf("// Semantics", StringComparison.Ordinal);
        var map = tokens.IndexOf("$dt-tokens:", StringComparison.Ordinal);

        Assert.True(
            semantics >= 0,
            "_tokens.scss no longer has a '// Semantics' divider, which is what tells the "
                + "reference tier from the semantic one.");
        Assert.True(map > semantics, "_tokens.scss no longer declares $dt-tokens after the semantics.");

        return
        [
            .. SemanticVariable.Matches(tokens[semantics..map])
                .Select(declaration => declaration.Groups["name"].Value),
        ];
    }

    private static string[] SemanticTokenNames()
    {
        var tokens = File.ReadAllText(Path.Combine(StylesDirectory, "_tokens.scss"));
        var map = tokens.IndexOf("$dt-tokens:", StringComparison.Ordinal);

        Assert.True(map >= 0, "_tokens.scss no longer declares a $dt-tokens map.");

        // Bounded at the map's own `);` so a later Sass map cannot add keys to the published surface.
        var close = tokens.IndexOf(");", map, StringComparison.Ordinal);

        Assert.True(close > map, "The $dt-tokens map in _tokens.scss is not closed.");

        return
        [
            .. TokenMapEntry.Matches(tokens[map..close]).Select(entry => entry.Groups["name"].Value),
        ];
    }
}
