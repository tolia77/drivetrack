using System.Net;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Domain.Drivers;
using DriveTrack.Integration.Tests.Persistence;
using DriveTrack.Integration.Tests.Support;

namespace DriveTrack.Integration.Tests.Deliveries;

public class ProofAssetRouteTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_bearer_caller_gets_the_bytes_and_the_stored_content_type()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new FakeAssetStore();

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, OutboundPorts.Replace(store));
        using var client = factory.CreateClient();

        var captured = await CaptureAsync(factory, client, cancellationToken);

        using var response = await ProofApi.AssetAsync(
            client, captured.SignatureAssetId, cancellationToken, token: captured.DriverToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/png", response.Content.Headers.ContentType?.MediaType);

        // Uploaded bytes are never inspected; nosniff stops a fake PNG rendering as markup on this origin.
        Assert.Equal(["nosniff"], response.Headers.GetValues("X-Content-Type-Options"));

        // Personal data: no shared cache or browser store, or a shared machine could replay it after sign-out.
        Assert.NotNull(response.Headers.CacheControl);
        Assert.True(response.Headers.CacheControl.Private);
        Assert.True(response.Headers.CacheControl.NoStore);

        Assert.Equal(ProofApi.Png, await response.Content.ReadAsByteArrayAsync(cancellationToken));
    }

    [Fact]
    public async Task A_cookie_caller_gets_the_bytes_from_the_same_route()
    {
        // The scheme is chosen by the credential presented, not the path.
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new FakeAssetStore();

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, OutboundPorts.Replace(store));
        using var client = factory.CreateClient(
            new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false,
                HandleCookies = false,
            });

        var captured = await CaptureAsync(factory, client, cancellationToken);

        var cookie = await ProofApi.CookieAsync(
            factory, captured.DriverEmail, FleetApi.Password, cancellationToken);

        using var response = await ProofApi.AssetAsync(
            client, captured.SignatureAssetId, cancellationToken, cookie: cookie);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/png", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(ProofApi.Png, await response.Content.ReadAsByteArrayAsync(cancellationToken));
    }

    [Fact]
    public async Task An_anonymous_request_is_an_enveloped_401_and_never_a_redirect()
    {
        // By default the cookie handler would 302 to /sign-in and the image request would end as 200 text/html.
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new FakeAssetStore();

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, OutboundPorts.Replace(store));
        using var client = factory.CreateClient(
            new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false,
                HandleCookies = false,
            });

        var captured = await CaptureAsync(factory, client, cancellationToken);

        using var response = await ProofApi.AssetAsync(
            client, captured.SignatureAssetId, cancellationToken);

        await FleetApi.AssertFailureAsync(
            response,
            HttpStatusCode.Unauthorized,
            ErrorCode.AUTH_UNAUTHENTICATED,
            cancellationToken);

        Assert.Null(response.Headers.Location);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Another_clients_asset_is_a_non_disclosing_404()
    {
        // Not found for both foreign and nonexistent ids, so the route can't be used to count assets.
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new FakeAssetStore();

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, OutboundPorts.Replace(store));
        using var client = factory.CreateClient();

        var captured = await CaptureAsync(factory, client, cancellationToken);
        var stranger = await DeliveryApi.ClientAsync(
            client, captured.DispatcherToken, cancellationToken);

        using (var refused = await ProofApi.AssetAsync(
                   client, captured.SignatureAssetId, cancellationToken, token: stranger.Token))
        {
            await FleetApi.AssertFailureAsync(
                refused,
                HttpStatusCode.NotFound,
                ErrorCode.COMMON_NOT_FOUND,
                cancellationToken);

            Assert.Equal("application/json", refused.Content.Headers.ContentType?.MediaType);
        }

        using var missing = await ProofApi.AssetAsync(
            client, captured.SignatureAssetId + 10_000, cancellationToken, token: stranger.Token);

        await FleetApi.AssertFailureAsync(
            missing,
            HttpStatusCode.NotFound,
            ErrorCode.COMMON_NOT_FOUND,
            cancellationToken);
    }

    [Fact]
    public async Task A_row_whose_object_the_store_no_longer_holds_is_a_404()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new FakeAssetStore();

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, OutboundPorts.Replace(store));
        using var client = factory.CreateClient();

        var captured = await CaptureAsync(factory, client, cancellationToken);

        store.Empty = true;

        using var response = await ProofApi.AssetAsync(
            client, captured.SignatureAssetId, cancellationToken, token: captured.DriverToken);

        await FleetApi.AssertFailureAsync(
            response,
            HttpStatusCode.NotFound,
            ErrorCode.COMMON_NOT_FOUND,
            cancellationToken);
    }

    [Fact]
    public async Task No_response_anywhere_carries_a_storage_key_or_an_absolute_store_url()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new FakeAssetStore();

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, OutboundPorts.Replace(store));
        using var client = factory.CreateClient();

        var captured = await CaptureAsync(factory, client, cancellationToken);

        using var read = await ProofApi.ReadAsync(
            client, captured.DispatcherToken, captured.DeliveryId, cancellationToken);

        var body = await read.Content.ReadAsStringAsync(cancellationToken);

        Assert.DoesNotContain("://", body, StringComparison.Ordinal);
        Assert.DoesNotContain("X-Amz", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Signature=", body, StringComparison.OrdinalIgnoreCase);

        Assert.All(store.Saved, saved =>
            Assert.DoesNotContain(saved.Key, body, StringComparison.Ordinal));
    }

    private sealed record Captured(
        string DispatcherToken,
        string DriverToken,
        string DriverEmail,
        int DeliveryId,
        int SignatureAssetId);

    private static async Task<Captured> CaptureAsync(
        ApiFactory factory,
        HttpClient client,
        CancellationToken cancellationToken)
    {
        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client,
            dispatcher,
            DeliveryApi.NewDelivery(driverId: driver.DriverId),
            cancellationToken);

        using var captured = await ProofApi.CaptureAsync(
            client, driver.Token, deliveryId, cancellationToken, signature: ProofApi.Png);

        Assert.Equal(HttpStatusCode.OK, captured.StatusCode);

        var view = await FleetApi.DataAsync(captured, cancellationToken);

        var signature = view.GetProperty("assets")
            .EnumerateArray()
            .First(asset => asset.GetProperty("kind").GetString() == "Signature");

        return new Captured(
            dispatcher,
            driver.Token,
            driver.Email,
            deliveryId,
            signature.GetProperty("id").GetInt32());
    }
}
