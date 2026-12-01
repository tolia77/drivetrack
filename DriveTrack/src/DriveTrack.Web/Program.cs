using System.Globalization;
using System.Text;
using DriveTrack.Application;
using DriveTrack.Application.Accounts.Authentication;
using DriveTrack.Application.Authorization;
using DriveTrack.Application.Deliveries;
using DriveTrack.Application.Deliveries.Proof;
using DriveTrack.Infrastructure;
using DriveTrack.Infrastructure.Identity;
using DriveTrack.Infrastructure.Persistence;
using DriveTrack.Web.Api.Envelope;
using DriveTrack.Web.Api.Json;
using DriveTrack.Web.Authentication;
using DriveTrack.Web.Components;
using DriveTrack.Web.Hubs;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.IdentityModel.Tokens;

// Composition root: the only file in DriveTrack.Web allowed to name Infrastructure types (LayeringTests).

const string CorsPolicyName = "DriveTrackCors";

// Compose serves plain HTTP, so the default is SameAsRequest; a TLS deployment sets Always.
const string SessionCookieSecurePolicyKey = "Session:CookieSecurePolicy";

// The session cookie is encrypted with this key ring, so it lives on a volume to survive container
// recreation. Absent leaves the framework default.
const string DataProtectionKeysPathKey = "DataProtection:KeysPath";

const string CultureCookieName = "drivetrack.culture";

const string SelectorScheme = AuthenticationSchemes.Selector;
const string CookieScheme = AuthenticationSchemes.Cookie;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents()
    .AddHubOptions(options =>
    {
        // A signature arrives as one base64 interop message, well above the 32 KiB default. Sized
        // from ProofAssetRules (base64 is 4/3) plus slack for framing, so the validator stays the
        // only definition of a legal asset.
        options.MaximumReceiveMessageSize =
            (ProofAssetRules.MaximumAssetBytes * 4 / 3) + (64 * 1024);
    });

builder.Services.AddInfrastructure(builder.Configuration, builder.Environment);

builder.Services.AddApplication();

// No ResourcesPath: IStringLocalizer<T> resolves the .resx from the type's full name.
builder.Services.AddLocalization();

builder.Services.AddControllers(options =>
    {
        // With SuppressModelStateInvalidFilter on, an unbindable body would reach the action as null
        // and become a 500; this refuses it as 422 first.
        options.Filters.Add<RequestBodyBindingFilter>();

        options.Filters.Add<EnvelopeResultFilter>();
    })
    .ConfigureApiBehaviorOptions(options =>
    {
        // No automatic 400 ProblemDetails: validation is an explicit call in the application service.
        options.SuppressModelStateInvalidFilter = true;

        // Defaults to on and rewrites NotFound()/Conflict()/Unauthorized() into problem documents.
        options.SuppressMapClientErrors = true;
    })
    .AddJsonOptions(options =>
    {
        // Enums as member names, typed identities as raw values (not {"value":3}).
        WireJson.Configure(options.JsonSerializerOptions);

        // Distinguishes "field not sent" from "field sent empty" for partial updates.
        options.JsonSerializerOptions.Converters.Add(new OptionalJsonConverterFactory());
    });

// The hub's JSON protocol needs the same converters as REST (the Blazor circuit uses BlazorPack).
builder.Services.AddSignalR()
    .AddJsonProtocol(options =>
    {
        WireJson.Configure(options.PayloadSerializerOptions);
    });

// A hub invocation has no HttpContext or circuit; SignalR's per-invocation scope makes this safe.
builder.Services.AddScoped<HubCaller>();

// One path-based scheme decision: /api/* is bearer-only, and a cookie there is never looked at.
var jwt = builder.Configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>() ?? new JwtOptions();

// Read before Build(): the cookie options callback runs lazily at first sign-in, so a bad value would
// fail a user's sign-in instead of start-up.
var sessionCookieSecurePolicy = RequireCookieSecurePolicy(
    builder.Configuration[SessionCookieSecurePolicyKey],
    SessionCookieSecurePolicyKey);

// Only blankness is checked eagerly; a bad path still fails lazily at the first key-ring use.
var dataProtectionKeysPath = RequireKeysPath(
    builder.Configuration[DataProtectionKeysPathKey],
    DataProtectionKeysPathKey);

// Explicit: the default derives from the content root, so another directory's build couldn't decrypt.
var dataProtection = builder.Services.AddDataProtection().SetApplicationName("DriveTrack");

if (dataProtectionKeysPath is not null)
{
    // Plaintext keys are accepted for the dev stack; a production deployment should add ProtectKeysWith*.
    dataProtection.PersistKeysToFileSystem(new DirectoryInfo(dataProtectionKeysPath));
}

builder.Services.AddAuthentication(SelectorScheme)
    .AddPolicyScheme(SelectorScheme, SelectorScheme, options =>
        options.ForwardDefaultSelector = context =>
            MachineSurface.PrefersBearer(context.Request)
                ? JwtBearerDefaults.AuthenticationScheme
                : CookieScheme)
    .AddCookie(CookieScheme, options =>
    {
        options.Cookie.Name = "drivetrack.session";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = sessionCookieSecurePolicy;
        options.LoginPath = "/sign-in";
        options.AccessDeniedPath = "/access-denied";
        options.ExpireTimeSpan = TimeSpan.FromDays(7);
        options.SlidingExpiration = true;

        // Machine surfaces (REST and the asset route) get an enveloped 401/403 instead of a redirect:
        // a redirected <img> receives HTML at 200 and breaks silently.
        options.Events.OnRedirectToLogin = context =>
            MachineSurface.WantsEnvelope(context.Request.Path)
                ? EnvelopeAuthenticationEvents.WriteChallengeAsync(context.HttpContext)
                : Redirect(context);

        options.Events.OnRedirectToAccessDenied = context =>
            MachineSurface.WantsEnvelope(context.Request.Path)
                ? EnvelopeAuthenticationEvents.WriteForbiddenAsync(context.HttpContext)
                : Redirect(context);

        // A sliding cookie is never re-checked by itself; compare its security stamp with the stored one.
        options.Events.OnSigningIn = SessionValidation.OnSigningInAsync;
        options.Events.OnValidatePrincipal = SessionValidation.OnValidatePrincipalAsync;
    })
    .AddJwtBearer(options =>
    {
        // Otherwise the handler renames claims to WS-Federation URIs and ICurrentUser reads none of them.
        options.MapInboundClaims = false;

        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwt.Issuer,
            ValidateAudience = true,
            ValidAudience = jwt.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = DriveTrackClaimTypes.Name,
            RoleClaimType = DriveTrackClaimTypes.Role,
        };

        // HandleResponse suppresses the default bodiless WWW-Authenticate 401.
        options.Events = new JwtBearerEvents
        {
            OnChallenge = context =>
            {
                context.HandleResponse();

                return EnvelopeAuthenticationEvents.WriteChallengeAsync(context.HttpContext);
            },
            OnForbidden = context => EnvelopeAuthenticationEvents.WriteForbiddenAsync(context.HttpContext),
        };
    });

builder.Services.AddAuthorization();

builder.Services.AddHttpContextAccessor();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddScoped<ICurrentUser, CurrentUser>();

builder.Services.AddScoped<ISessionService, SessionService>();

// Re-checks the session every interval, so an open tab ends with its account.
builder.Services.AddScoped<AuthenticationStateProvider, RevalidatingSessionStateProvider>();

// An explicit origin list, never a wildcard; unset allows no cross-origin caller.
var corsOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins");

var allowedOrigins = corsOrigins.Get<string[]>() ?? [];

// Validated eagerly: the policy lambda is lazy, and a wildcard either throws at the first request or
// silently matches nobody. Iterates GetChildren() so errors name the configured key (__0, __2), not
// the bound array index.
foreach (var configured in corsOrigins.GetChildren())
{
    RequireExplicitOrigin(configured.Value, configured.Path);
}

builder.Services.AddCors(options =>
{
    options.AddPolicy(CorsPolicyName, policy =>
    {
        policy.WithOrigins(allowedOrigins)
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials();
    });
});

var app = builder.Build();

await app.Services.GetRequiredService<DatabaseMigrator>()
    .MigrateAsync(app.Lifetime.ApplicationStopping);

await app.Services.GetRequiredService<IdentitySeeder>()
    .SeedAsync(app.Lifetime.ApplicationStopping);

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);

// No UseHttpsRedirection: compose serves plain HTTP and TLS is not configured here.

// Only the culture cookie selects a language: not Accept-Language, not ?culture=. Ukrainian is the
// default and what the neutral .resx files hold.
var ukrainian = new CultureInfo("uk-UA");
var english = new CultureInfo("en-US");
CultureInfo[] supportedCultures = [ukrainian, english];

// Background work (notification e-mails) runs outside any request, so the thread defaults are set
// before the host starts.
CultureInfo.DefaultThreadCurrentCulture = ukrainian;
CultureInfo.DefaultThreadCurrentUICulture = ukrainian;

app.UseRequestLocalization(new RequestLocalizationOptions
{
    DefaultRequestCulture = new RequestCulture(ukrainian),
    SupportedCultures = supportedCultures,
    SupportedUICultures = supportedCultures,
    RequestCultureProviders = [new CookieRequestCultureProvider { CookieName = CultureCookieName }],
});

app.UseCors(CorsPolicyName);

// Machine surfaces get the envelope (including unmatched routes); the Blazor shell keeps HTML error
// pages. The asset route's successful stream is already written, so only its failures are wrapped.
app.UseWhen(
    context => MachineSurface.WantsEnvelope(context.Request.Path),
    branch => branch.UseMiddleware<ApiEnvelopeMiddleware>());

app.UseAuthentication();
app.UseAuthorization();

app.UseAntiforgery();

app.MapControllers();

// The only way to read proof asset bytes. Outside /api so a browser <img> can use the cookie;
// IAccessGuard narrows the query, so another client's asset is not found rather than refused.
app.MapGet(
    MachineSurface.ProofAssetPrefix + "/{assetId:int}",
    async (int assetId, HttpContext context, IProofOfDeliveryService proofs, CancellationToken cancellationToken) =>
    {
        var asset = await proofs.OpenAssetAsync(assetId, cancellationToken);

        // User-uploaded bytes under a declared type: nosniff stops a fake PNG being rendered as markup.
        context.Response.Headers.XContentTypeOptions = "nosniff";

        // Personal data: no shared or browser cache may keep it.
        context.Response.Headers.CacheControl = "private, no-store";

        return Results.Stream(asset.Content, asset.ContentType);
    })
    .RequireAuthorization();

// A POST so links and images cannot trigger it; the cookie scheme by name because the selector would
// otherwise pick the bearer handler.
app.MapPost("/sign-out", async (HttpContext context, IAntiforgery antiforgery) =>
{
    // UseAntiforgery only checks endpoints that bind form values, so validate explicitly.
    try
    {
        await antiforgery.ValidateRequestAsync(context);
    }
    catch (AntiforgeryValidationException)
    {
        return Results.BadRequest();
    }

    await context.SignOutAsync(CookieScheme);

    return Results.Redirect("/");
});

// A form POST, because a live circuit cannot write a cookie. Antiforgery is validated explicitly
// for the same reason as /sign-out.
app.MapPost("/set-culture", async (HttpContext context, IAntiforgery antiforgery) =>
{
    // ReadFormAsync throws without a form content type, which would be a 500.
    if (!context.Request.HasFormContentType)
    {
        return Results.BadRequest();
    }

    try
    {
        await antiforgery.ValidateRequestAsync(context);
    }
    catch (AntiforgeryValidationException)
    {
        return Results.BadRequest();
    }

    var form = await context.Request.ReadFormAsync(context.RequestAborted);

    // Matched against the supported list, and the matched culture is written, so an unsupported
    // culture never sits in the cookie. Unknown values are ignored silently.
    var requested = form["culture"].ToString();
    var selected = Array.Find(
        supportedCultures,
        culture => string.Equals(culture.Name, requested, StringComparison.OrdinalIgnoreCase));

    if (selected is not null)
    {
        context.Response.Cookies.Append(
            CultureCookieName,
            CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(selected)),
            new CookieOptions
            {
                // MaxAge rather than Expires: an absolute expiry would need the ambient clock, which
                // this codebase forbids.
                MaxAge = TimeSpan.FromDays(365),

                // Carries no identity, so not subject to consent gating.
                IsEssential = true,
                Path = "/",
                SameSite = SameSiteMode.Lax,

                HttpOnly = true,

                // Follows the session cookie's policy; SameAsRequest is spelled out as IsHttps.
                Secure = sessionCookieSecurePolicy switch
                {
                    CookieSecurePolicy.Always => true,
                    CookieSecurePolicy.None => false,
                    _ => context.Request.IsHttps,
                },
            });
    }

    // Without this the endpoint is an open redirect.
    var returnUrl = form["returnUrl"].ToString();
    var urlHelper = new UrlHelper(
        new ActionContext(context, context.GetRouteData(), new ActionDescriptor()));

    // IsLocalUrl alone admits "~/..." (emitted verbatim) and control characters (CR/LF would throw
    // at header-write time), so both are refused here.
    var local = returnUrl.StartsWith('/')
        && !returnUrl.Any(char.IsControl)
        && urlHelper.IsLocalUrl(returnUrl);

    return Results.Redirect(local ? returnUrl : "/");
});

// Outside /api: /api/* is bearer-only and a browser holds a cookie. Outside the envelope branch:
// the envelope would break SignalR's negotiate and poll responses. Expired sign-ins close the
// connection; revocation is ChatHub's per-call session check.
app.MapHub<ChatHub>("/hubs/chat", options => options.CloseOnAuthenticationExpiration = true);

// Development only. MapStaticAssets answers 304 against a build-time ETag, so under dotnet watch the
// browser keeps a stale fingerprinted file forever. Dropping validators and sending no-store fixes that.
if (app.Environment.IsDevelopment())
{
    app.Use(async (context, next) =>
    {
        context.Request.Headers.Remove("If-None-Match");
        context.Request.Headers.Remove("If-Modified-Since");

        context.Response.OnStarting(() =>
        {
            // Keep an existing no-store value (the proof asset route's private, no-store).
            var current = context.Response.Headers.CacheControl.ToString();

            if (!current.Contains("no-store", StringComparison.OrdinalIgnoreCase))
            {
                context.Response.Headers.CacheControl = "no-store";
            }

            return Task.CompletedTask;
        });

        await next(context);
    });
}

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

await app.RunAsync();

static Task Redirect(RedirectContext<CookieAuthenticationOptions> context)
{
    context.Response.Redirect(context.RedirectUri);

    return Task.CompletedTask;
}

static void RequireExplicitOrigin(string? origin, string key)
{
    var variable = key.Replace(":", "__", StringComparison.Ordinal);

    // Compose forwards Cors__AllowedOrigins__0 unconditionally, so an unset variable arrives blank.
    if (string.IsNullOrWhiteSpace(origin))
    {
        throw new InvalidOperationException(
            $"Configuration value '{key}' is missing or blank. Set the '{variable}' environment "
                + "variable (see .env.example) to an origin of the form scheme://host[:port], or "
                + "remove that line from .env and from the app service's environment block in "
                + "compose.dev.yaml to allow no cross-origin caller at all.");
    }

    // Any wildcard: the policy allows credentials, and subdomain wildcards would match nothing anyway.
    if (origin.Contains('*', StringComparison.Ordinal))
    {
        throw new InvalidOperationException(
            $"Configuration value '{key}' is '{origin}', which is a wildcard. An explicit "
                + "origin list is required: this policy allows credentials, and a wildcard paired with "
                + $"credentials is exactly what the list exists to forbid. Set the '{variable}' environment "
                + "variable (see .env.example) to one concrete origin, and give every further "
                + "origin its own numbered key here and in compose.dev.yaml.");
    }

    // WithOrigins matches the Origin header by ordinal equality, so anything Uri would normalize
    // (default port, case, whitespace) would match nobody; GetLeftPart rejects those along with a path
    // or trailing slash. '@' is searched directly because the authority keeps userinfo verbatim.
    if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)
        || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        || origin.Contains('@', StringComparison.Ordinal)
        || !string.Equals(uri.GetLeftPart(UriPartial.Authority), origin, StringComparison.Ordinal))
    {
        throw new InvalidOperationException(
            $"Configuration value '{key}' is '{origin}', which is not the origin a browser would "
                + "send. The value is compared against the Origin header character for character, so "
                + "it must be exactly http:// or https://, a lower-case host, and a port only when it "
                + "is not the default one - no ':80' on http and no ':443' on https, no upper case, "
                + "no surrounding whitespace, no credentials before the host, and no path, query, "
                + $"fragment or trailing slash. Set the '{variable}' environment variable (see "
                + ".env.example) to the origin exactly as the browser sends it.");
    }
}

static CookieSecurePolicy RequireCookieSecurePolicy(string? configured, string key)
{
    // Absent takes the default; blank (an emptied line) is refused below.
    if (configured is null)
    {
        return CookieSecurePolicy.SameAsRequest;
    }

    foreach (var policy in Enum.GetValues<CookieSecurePolicy>())
    {
        if (string.Equals(configured, policy.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            return policy;
        }
    }

    // Matched by name: Enum.TryParse would also accept ordinals and comma-separated combinations.
    var variable = key.Replace(":", "__", StringComparison.Ordinal);

    throw new InvalidOperationException(
        $"Configuration value '{key}' is '{configured}', which does not name a cookie Secure "
            + $"policy. Set the '{variable}' environment variable (see .env.example) to one of "
            + $"'{string.Join("', '", Enum.GetNames<CookieSecurePolicy>())}' - matched by name, "
            + "case-insensitively - or remove it entirely to take the 'SameAsRequest' default. A "
            + "number is not a spelling of any of them: the ordinals behind these names run 0, 1, 2 "
            + "in the order listed above, which no name reveals and nothing here promises to keep, "
            + "so a digit selects a policy by accident. A blank value is refused rather than taken "
            + "as absent, so an emptied line is never mistaken for a request for the default.");
}

// Absent takes the framework default; blank is refused rather than read as absent.
static string? RequireKeysPath(string? configured, string key)
{
    if (configured is null)
    {
        return null;
    }

    if (!string.IsNullOrWhiteSpace(configured))
    {
        return configured;
    }

    var variable = key.Replace(":", "__", StringComparison.Ordinal);

    throw new InvalidOperationException(
        $"Configuration value '{key}' is blank, which names no directory for the Data Protection key "
            + $"ring. Set the '{variable}' environment variable to a directory that outlives the "
            + "container - compose.dev.yaml pins it to a path backed by a named volume, see there - "
            + "or remove it entirely to take the framework default. A blank value is "
            + "refused rather than taken as absent, so an emptied line is never mistaken for a "
            + "request for the default.");
}

// Public so WebApplicationFactory<Program> can boot this exact pipeline.
public partial class Program;
