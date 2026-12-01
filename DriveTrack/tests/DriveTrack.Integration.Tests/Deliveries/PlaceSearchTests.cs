using System.Net;
using DriveTrack.Application.Abstractions.Outbound;
using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Domain.Accounts;
using DriveTrack.Integration.Tests.Persistence;
using DriveTrack.Integration.Tests.Support;

namespace DriveTrack.Integration.Tests.Deliveries;

public class PlaceSearchTests(PostgresFixture postgres)
{
    private static readonly GeocodedPlace[] Matches =
    [
        new("Київ, вулиця Хрещатик, 1", 50.4472, 30.5222),
        new("Київ, вулиця Хрещатик, 22", 50.4489, 30.5231),
    ];

    [Fact]
    public async Task A_dispatcher_gets_a_match_with_the_point_a_map_click_would_have_set()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var geocoder = new FakeGeocoder { Matches = Matches };

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString,
            cancellationToken,
            OutboundPorts.Replace(geocoder, new FakeEmailSender()));

        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        using var response = await SearchAsync(client, dispatcher, "Хрещатик", cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var places = (await FleetApi.DataAsync(response, cancellationToken)).EnumerateArray().ToArray();

        Assert.Equal(2, places.Length);
        Assert.Equal(Matches[0].Address, places[0].GetProperty("address").GetString());

        var point = places[0].GetProperty("point");

        Assert.Equal(Matches[0].Latitude, point.GetProperty("latitude").GetDouble());
        Assert.Equal(Matches[0].Longitude, point.GetProperty("longitude").GetDouble());

        Assert.Equal(new[] { "Хрещатик" }, geocoder.Searched);
    }

    [Fact]
    public async Task An_administrator_gets_matches_for_the_reason_they_get_everything_else()
    {
        // An admin passes RequireRole(Dispatcher) by rule.
        var cancellationToken = TestContext.Current.CancellationToken;

        var geocoder = new FakeGeocoder { Matches = Matches };

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString,
            cancellationToken,
            OutboundPorts.Replace(geocoder, new FakeEmailSender()));

        using var client = factory.CreateClient();

        var admin = await FleetApi.TokenAsync(factory, client, UserRole.Admin, cancellationToken);

        using var response = await SearchAsync(client, admin, "Хрещатик", cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task A_driver_is_refused_before_the_query_is_even_looked_at()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var geocoder = new FakeGeocoder { Matches = Matches };

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString,
            cancellationToken,
            OutboundPorts.Replace(geocoder, new FakeEmailSender()));

        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        using (var response = await SearchAsync(client, driver.Token, "Хрещатик", cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                response,
                HttpStatusCode.Forbidden,
                ErrorCode.AUTH_FORBIDDEN,
                cancellationToken);
        }

        Assert.Empty(geocoder.Searched);
    }

    [Fact]
    public async Task A_client_gets_matches_because_their_own_request_form_sets_two_points()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var geocoder = new FakeGeocoder { Matches = Matches };

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString,
            cancellationToken,
            OutboundPorts.Replace(geocoder, new FakeEmailSender()));

        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var customer = await DeliveryApi.ClientAsync(client, dispatcher, cancellationToken);

        using var response = await SearchAsync(client, customer.Token, "Хрещатик", cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var places = (await FleetApi.DataAsync(response, cancellationToken)).EnumerateArray().ToArray();

        Assert.Equal(2, places.Length);
        Assert.Equal(Matches[0].Address, places[0].GetProperty("address").GetString());
    }

    [Fact]
    public async Task A_client_with_no_client_row_is_refused_rather_than_widened()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var geocoder = new FakeGeocoder { Matches = Matches };

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString,
            cancellationToken,
            OutboundPorts.Replace(geocoder, new FakeEmailSender()));

        using var client = factory.CreateClient();

        var email = FleetApi.UniqueEmail();

        await using (var unitOfWork = await factory.Database.UnitOfWorkFactory
                         .CreateAsync(cancellationToken))
        {
            await unitOfWork.Users.EnsureRoleAsync(UserRole.Client, cancellationToken);

            await unitOfWork.Users.CreateAsync(
                new NewUserAccount("Олена", "Петренко", email),
                FleetApi.Password,
                UserRole.Client,
                cancellationToken);

            await unitOfWork.CommitAsync(cancellationToken);
        }

        var token = await FleetApi.SignInAsync(client, email, FleetApi.Password, cancellationToken);

        using (var response = await SearchAsync(client, token, "Хрещатик", cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                response,
                HttpStatusCode.Forbidden,
                ErrorCode.AUTH_FORBIDDEN,
                cancellationToken);
        }

        Assert.Empty(geocoder.Searched);
    }

    [Theory]
    [InlineData("Хр")]
    [InlineData("")]
    [InlineData("   ")]
    public async Task A_query_under_three_characters_is_refused_before_anything_leaves_the_process(
        string query)
    {
        // The minimum length stops one geocoder request per keystroke.
        var cancellationToken = TestContext.Current.CancellationToken;

        var geocoder = new FakeGeocoder { Matches = Matches };

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString,
            cancellationToken,
            OutboundPorts.Replace(geocoder, new FakeEmailSender()));

        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        using (var response = await SearchAsync(client, dispatcher, query, cancellationToken))
        {
            await FleetApi.AssertFailureAsync(
                response,
                HttpStatusCode.UnprocessableEntity,
                ErrorCode.COMMON_VALIDATION_FAILED,
                cancellationToken);
        }

        Assert.Empty(geocoder.Searched);
    }

    [Fact]
    public async Task An_omitted_query_is_refused_like_a_blank_one()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var geocoder = new FakeGeocoder { Matches = Matches };

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString,
            cancellationToken,
            OutboundPorts.Replace(geocoder, new FakeEmailSender()));

        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        using var response = await FleetApi.SendAsync(
            client,
            HttpMethod.Get,
            "/api/deliveries/places",
            dispatcher,
            body: null,
            cancellationToken);

        await FleetApi.AssertFailureAsync(
            response,
            HttpStatusCode.UnprocessableEntity,
            ErrorCode.COMMON_VALIDATION_FAILED,
            cancellationToken);

        Assert.Empty(geocoder.Searched);
    }

    private static Task<HttpResponseMessage> SearchAsync(
        HttpClient client,
        string? token,
        string query,
        CancellationToken cancellationToken) =>
        FleetApi.SendAsync(
            client,
            HttpMethod.Get,
            "/api/deliveries/places?query=" + Uri.EscapeDataString(query),
            token,
            body: null,
            cancellationToken);
}
