using System.Net;
using System.Reflection;
using DriveTrack.Application;
using DriveTrack.Application.Authorization;
using DriveTrack.Integration.Tests.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Testing;

namespace DriveTrack.Integration.Tests.Authorization;

/// <summary>
/// Refusals arrive as the cookie handler's 302, because the router applies [Authorize] as endpoint
/// metadata. The in-circuit NotAuthorized path (200 plus navigation) is deliberately not accepted.
/// </summary>
public class ScreenBoundaryTests(PostgresFixture postgres)
{
    public static TheoryData<string> Routes
    {
        get
        {
            var data = new TheoryData<string>();

            foreach (var row in ScreenMatrix.Rows)
            {
                data.Add(row.Route);
            }

            return data;
        }
    }

    [Fact]
    public void Every_routable_page_has_a_row_and_every_row_names_a_page()
    {
        var reflected = ScreenMatrix.ReflectedRoutes().ToHashSet(StringComparer.Ordinal);
        var declared = ScreenMatrix.Rows.Select(row => row.Route).ToHashSet(StringComparer.Ordinal);

        Assert.Empty(reflected.Except(declared, StringComparer.Ordinal).Order(StringComparer.Ordinal));
        Assert.Empty(declared.Except(reflected, StringComparer.Ordinal).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void The_pages_reachable_without_a_session_are_exactly_the_six_that_have_to_be()
    {
        // Read from attributes: with no fallback policy, a page missing its attribute is silently anonymous.
        var anonymous = ScreenMatrix.ReflectedRoutes()
            .Where(route => IsAnonymous(ScreenMatrix.ComponentFor(route)))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(ScreenMatrix.AnonymousRoutes.Order(StringComparer.Ordinal).ToArray(), anonymous);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public void The_role_list_on_the_page_is_the_one_the_table_states(string route)
    {
        var row = ScreenMatrix.Rows.Single(candidate =>
            string.Equals(candidate.Route, route, StringComparison.Ordinal));

        var declared = ScreenMatrix.DeclaredRoles(ScreenMatrix.ComponentFor(route));

        if (row.Refusal == ScreenRefusal.Router)
        {
            Assert.Equal(
                row.Allowed.Order().ToArray(),
                declared.Order().ToArray());

            return;
        }

        // Bare [Authorize] carries no roles on purpose: the service is the refusal.
        Assert.Empty(declared);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task An_anonymous_caller_is_sent_to_sign_in_or_served_an_open_page(string route)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = await AuthorizationWorld.InstanceAsync(postgres.ConnectionString, cancellationToken);
        var row = ScreenMatrix.Rows.Single(candidate =>
            string.Equals(candidate.Route, route, StringComparison.Ordinal));

        using var client = Client(world);
        using var response = await GetAsync(client, row.Path, cookie: null, cancellationToken);

        if (row.Refusal == ScreenRefusal.None)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            return;
        }

        await AssertSentToAsync(response, "/sign-in", cancellationToken);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task A_wrong_role_gets_no_screen_content_and_is_sent_to_access_denied(string route)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var world = await AuthorizationWorld.InstanceAsync(postgres.ConnectionString, cancellationToken);
        var row = ScreenMatrix.Rows.Single(candidate =>
            string.Equals(candidate.Route, route, StringComparison.Ordinal));

        using var client = Client(world);

        foreach (var role in EndpointMatrix.Roles)
        {
            using var response = await GetAsync(
                client, row.Path, world.CookieFor(role), cancellationToken);

            if (row.Allowed.Contains(role))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);

                continue;
            }

            await AssertSentToAsync(response, "/access-denied", cancellationToken);
        }
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public void A_page_whose_refusal_is_service_side_names_the_capability_that_takes_it(string route)
    {
        // Checks only that the named members exist, not that the method calls that guard member.
        var row = ScreenMatrix.Rows.Single(candidate =>
            string.Equals(candidate.Route, route, StringComparison.Ordinal));

        if (row.Refusal != ScreenRefusal.Service)
        {
            Assert.Null(row.Service);
            Assert.Null(row.Guard);

            return;
        }

        var parts = row.Service!.Split('.');

        var type = ApplicationAssembly.Assembly
            .GetTypes()
            .Single(candidate => string.Equals(candidate.Name, parts[0], StringComparison.Ordinal));

        Assert.NotNull(type.GetMethod(parts[1], BindingFlags.Public | BindingFlags.Instance));
        Assert.DoesNotContain(row.Service, PublicEntryPoints.Methods, StringComparer.Ordinal);
        Assert.NotNull(typeof(IAccessGuard).GetMethod(row.Guard!));
    }

    private static HttpClient Client(AuthorizationWorld world) =>
        world.Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            // No redirects and no cookie jar: the destination is the assertion, and a jar would leak sessions.
            AllowAutoRedirect = false,
            HandleCookies = false,
        });

    private static async Task<HttpResponseMessage> GetAsync(
        HttpClient client,
        string route,
        string? cookie,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(route, UriKind.Relative));

        if (cookie is not null)
        {
            request.Headers.Add("Cookie", cookie);
        }

        return await client.SendAsync(request, cancellationToken);
    }

    /// <summary>Asserts status and Location rather than body, so a 200 page linking to /sign-in cannot pass.</summary>
    private static async Task AssertSentToAsync(
        HttpResponseMessage response,
        string destination,
        CancellationToken cancellationToken)
    {
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        var location = response.Headers.Location?.OriginalString;

        Assert.NotNull(location);
        Assert.Contains(destination, location, StringComparison.Ordinal);

        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        Assert.DoesNotContain("<h1", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<main", body, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>[AllowAnonymous] wins over [Authorize]; a page with neither is anonymous too.</summary>
    private static bool IsAnonymous(Type component) =>
        component.GetCustomAttribute<AllowAnonymousAttribute>() is not null
        || component.GetCustomAttribute<AuthorizeAttribute>() is null;
}
