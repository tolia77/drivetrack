using System.Net;
using System.Text.Json;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Application.Deliveries.Proof;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Domain.Drivers;
using DriveTrack.Integration.Tests.Persistence;
using DriveTrack.Integration.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;

namespace DriveTrack.Integration.Tests.Deliveries;

public class ProofOfDeliveryTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_capture_stores_every_asset_and_answers_the_proof()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new FakeAssetStore();

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, OutboundPorts.Replace(store));
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client,
            dispatcher,
            DeliveryApi.NewDelivery(driverId: driver.DriverId),
            cancellationToken);

        using (var captured = await ProofApi.CaptureAsync(
                   client, driver.Token, deliveryId, cancellationToken, signature: ProofApi.Png))
        {
            Assert.Equal(HttpStatusCode.OK, captured.StatusCode);

            var view = await FleetApi.DataAsync(captured, cancellationToken);

            Assert.Equal(deliveryId, view.GetProperty("deliveryId").GetInt32());
            Assert.Equal("Олена Петренко", view.GetProperty("recipientName").GetString());
            Assert.Equal(50.4501, view.GetProperty("captureLocation")
                .GetProperty("point").GetProperty("latitude").GetDouble());

            var assets = view.GetProperty("assets").EnumerateArray().ToArray();

            // A binder sweeping every file into photographs would produce three.
            Assert.Equal(2, assets.Length);
            Assert.Equal(nameof(ProofAssetKind.Signature), assets[0].GetProperty("kind").GetString());
            Assert.Equal("image/png", assets[0].GetProperty("contentType").GetString());
            Assert.Equal(nameof(ProofAssetKind.Photo), assets[1].GetProperty("kind").GetString());
        }

        Assert.Equal(2, store.Saved.Count);
        Assert.Equal(ProofApi.Png, store.Saved[0].Content);
        Assert.Equal("image/png", store.Saved[0].ContentType);

        // The writes run after the commit, so they must use a non-cancellable token or a hang-up loses
        // evidence a committed proof already names.
        Assert.All(store.Saved, saved => Assert.False(saved.Token.CanBeCanceled));
    }

    [Fact]
    public async Task A_shouted_content_type_is_kept_in_its_one_lower_case_spelling()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new FakeAssetStore();

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, OutboundPorts.Replace(store));
        using var client = factory.CreateClient();

        var (token, deliveryId) = await AssignedAsync(factory, client, cancellationToken);

        using (var captured = await ProofApi.CaptureAsync(
                   client,
                   token,
                   deliveryId,
                   cancellationToken,
                   signature: ProofApi.Png,
                   photoContentType: "IMAGE/JPEG"))
        {
            Assert.Equal(HttpStatusCode.OK, captured.StatusCode);

            var view = await FleetApi.DataAsync(captured, cancellationToken);

            var photo = view.GetProperty("assets").EnumerateArray()
                .Single(asset => asset.GetProperty("kind").GetString() == nameof(ProofAssetKind.Photo));

            Assert.Equal("image/jpeg", photo.GetProperty("contentType").GetString());
        }

        await using var context = await factory.Database.ContextFactory
            .CreateDbContextAsync(cancellationToken);

        var stored = await context.ProofOfDeliveries
            .AsNoTracking()
            .Include(proof => proof.Assets)
            .SingleAsync(proof => proof.DeliveryId == deliveryId, cancellationToken);

        var storedPhoto = Assert.Single(stored.Assets, asset => asset.Kind == ProofAssetKind.Photo);

        Assert.Equal("image/jpeg", storedPhoto.ContentType);
        Assert.Equal(
            "image/jpeg",
            Assert.Single(store.Saved, saved => saved.Key == storedPhoto.StorageKey).ContentType);
    }

    [Fact]
    public async Task Every_committed_storage_key_resolves_in_the_store()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new FakeAssetStore();

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, OutboundPorts.Replace(store));
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client,
            dispatcher,
            DeliveryApi.NewDelivery(driverId: driver.DriverId),
            cancellationToken);

        await ProofApi.CaptureOkAsync(client, driver.Token, deliveryId, cancellationToken);

        await using var context = await factory.Database.ContextFactory
            .CreateDbContextAsync(cancellationToken);

        var stored = await context.ProofOfDeliveries
            .AsNoTracking()
            .Include(proof => proof.Assets)
            .SingleAsync(proof => proof.DeliveryId == deliveryId, cancellationToken);

        var keys = stored.Assets.Select(asset => asset.StorageKey).Order(StringComparer.Ordinal);

        Assert.Equal(
            store.Saved.Select(saved => saved.Key).Order(StringComparer.Ordinal),
            keys);

        Assert.All(stored.Assets, asset =>
        {
            Assert.DoesNotContain("://", asset.StorageKey, StringComparison.Ordinal);
            Assert.DoesNotContain("/proof-assets", asset.StorageKey, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task A_dispatcher_may_capture_and_is_told_who_did()
    {
        // The only path that answers a non-null capturedByName: dispatch capturing.
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new FakeAssetStore();

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, OutboundPorts.Replace(store));
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client, dispatcher, DeliveryApi.NewDelivery(), cancellationToken);

        using var captured = await ProofApi.CaptureAsync(
            client, dispatcher, deliveryId, cancellationToken, signature: ProofApi.Png);

        Assert.Equal(HttpStatusCode.OK, captured.StatusCode);

        var view = await FleetApi.DataAsync(captured, cancellationToken);

        Assert.Equal("Диспетчер Тестовий", view.GetProperty("capturedByName").GetString());
        Assert.Equal(2, store.Saved.Count);
    }

    [Fact]
    public async Task A_capture_on_a_delivered_parcel_is_allowed()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new FakeAssetStore();

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, OutboundPorts.Replace(store));
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client,
            dispatcher,
            DeliveryApi.NewDelivery(driverId: driver.DriverId),
            cancellationToken);

        await MoveAsync(client, driver.Token, deliveryId, DeliveryStatus.InTransit, cancellationToken);

        await MoveAsync(
            client,
            driver.Token,
            deliveryId,
            DeliveryStatus.Delivered,
            cancellationToken,
            note: "Передано, знімок додам пізніше");

        await ProofApi.CaptureOkAsync(client, driver.Token, deliveryId, cancellationToken);

        Assert.Equal(2, store.Saved.Count);
    }

    [Fact]
    public async Task A_second_capture_is_refused_and_the_first_is_untouched()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new FakeAssetStore();

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, OutboundPorts.Replace(store));
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client,
            dispatcher,
            DeliveryApi.NewDelivery(driverId: driver.DriverId),
            cancellationToken);

        await ProofApi.CaptureOkAsync(client, driver.Token, deliveryId, cancellationToken);

        var first = await ProofAsync(client, dispatcher, deliveryId, cancellationToken);

        using (var refused = await ProofApi.CaptureAsync(
                   client,
                   driver.Token,
                   deliveryId,
                   cancellationToken,
                   recipientName: "Хтось інший",
                   signature: ProofApi.Png))
        {
            await FleetApi.AssertFailureAsync(
                refused,
                HttpStatusCode.Conflict,
                ErrorCode.DELIVERY_PROOF_ALREADY_CAPTURED,
                cancellationToken);
        }

        var second = await ProofAsync(client, dispatcher, deliveryId, cancellationToken);

        Assert.Equal("Олена Петренко", second.GetProperty("recipientName").GetString());
        Assert.Equal(
            first.GetProperty("capturedAt").GetString(),
            second.GetProperty("capturedAt").GetString());

        Assert.Equal(2, store.Saved.Count);
    }

    [Fact]
    public async Task Two_captures_racing_for_one_delivery_leave_one_proof_and_one_409()
    {
        // Both requests pass the early check; the loser hits the in-transaction re-check or the unique index,
        // which must map to the same code.
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new FakeAssetStore();

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, OutboundPorts.Replace(store));
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client,
            dispatcher,
            DeliveryApi.NewDelivery(driverId: driver.DriverId),
            cancellationToken);

        var first = ProofApi.CaptureAsync(
            client, driver.Token, deliveryId, cancellationToken, signature: ProofApi.Png);
        var second = ProofApi.CaptureAsync(
            client,
            driver.Token,
            deliveryId,
            cancellationToken,
            recipientName: "Хтось інший",
            signature: ProofApi.Png);

        var responses = await Task.WhenAll(first, second);

        try
        {
            var statuses = responses.Select(response => response.StatusCode).Order().ToArray();

            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], statuses);

            var loser = responses.Single(response => response.StatusCode == HttpStatusCode.Conflict);

            await FleetApi.AssertFailureAsync(
                loser,
                HttpStatusCode.Conflict,
                ErrorCode.DELIVERY_PROOF_ALREADY_CAPTURED,
                cancellationToken);
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }

        await using var context = await factory.Database.ContextFactory
            .CreateDbContextAsync(cancellationToken);

        var stored = await context.ProofOfDeliveries
            .AsNoTracking()
            .Include(proof => proof.Assets)
            .SingleAsync(proof => proof.DeliveryId == deliveryId, cancellationToken);

        Assert.Equal(
            stored.Assets.Select(asset => asset.StorageKey).Order(StringComparer.Ordinal),
            store.Saved.Select(saved => saved.Key).Order(StringComparer.Ordinal));

        Assert.Equal(2, store.Saved.Count);
    }

    [Fact]
    public async Task A_client_may_not_capture_and_nothing_reaches_the_store()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new FakeAssetStore();

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, OutboundPorts.Replace(store));
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var customer = await DeliveryApi.ClientAsync(client, dispatcher, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client,
            dispatcher,
            DeliveryApi.NewDelivery(clientId: customer.ClientId),
            cancellationToken);

        using (var refused = await ProofApi.CaptureAsync(
                   client, customer.Token, deliveryId, cancellationToken, signature: ProofApi.Png))
        {
            await FleetApi.AssertFailureAsync(
                refused,
                HttpStatusCode.Forbidden,
                ErrorCode.AUTH_FORBIDDEN,
                cancellationToken);
        }

        Assert.Empty(store.Saved);
    }

    [Fact]
    public async Task A_driver_who_is_not_carrying_the_parcel_is_refused_before_the_store()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new FakeAssetStore();

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, OutboundPorts.Replace(store));
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var mine = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);
        var theirs = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client,
            dispatcher,
            DeliveryApi.NewDelivery(driverId: mine.DriverId),
            cancellationToken);

        using (var refused = await ProofApi.CaptureAsync(
                   client, theirs.Token, deliveryId, cancellationToken, signature: ProofApi.Png))
        {
            await FleetApi.AssertFailureAsync(
                refused,
                HttpStatusCode.Forbidden,
                ErrorCode.AUTH_FORBIDDEN,
                cancellationToken);
        }

        Assert.Empty(store.Saved);

        await ProofApi.CaptureOkAsync(client, mine.Token, deliveryId, cancellationToken);
    }

    [Fact]
    public async Task An_asset_of_a_type_a_proof_may_not_carry_is_refused_before_the_store()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new FakeAssetStore();

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, OutboundPorts.Replace(store));
        using var client = factory.CreateClient();

        var (driverToken, deliveryId) = await AssignedAsync(factory, client, cancellationToken);

        using (var refused = await ProofApi.CaptureAsync(
                   client,
                   driverToken,
                   deliveryId,
                   cancellationToken,
                   signature: ProofApi.Png,
                   photoContentType: "application/pdf"))
        {
            await FleetApi.AssertFailureAsync(
                refused,
                HttpStatusCode.UnprocessableContent,
                ErrorCode.COMMON_VALIDATION_FAILED,
                cancellationToken);

            await AssertFieldMessageAsync(
                factory,
                refused,
                ErrorCode.DELIVERY_PROOF_ASSET_TYPE_NOT_ALLOWED,
                cancellationToken);
        }

        Assert.Empty(store.Saved);
    }

    [Fact]
    public async Task An_oversized_asset_is_refused_before_the_store()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new FakeAssetStore();

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, OutboundPorts.Replace(store));
        using var client = factory.CreateClient();

        var (driverToken, deliveryId) = await AssignedAsync(factory, client, cancellationToken);

        // Over the per-asset cap but under the request cap, so the validator refuses it rather than a 413.
        var oversized = new byte[DriveTrack.Application.Deliveries.Proof.ProofAssetRules.MaximumAssetBytes + 1];

        using (var refused = await ProofApi.CaptureAsync(
                   client,
                   driverToken,
                   deliveryId,
                   cancellationToken,
                   signature: ProofApi.Png,
                   photos: [oversized]))
        {
            await FleetApi.AssertFailureAsync(
                refused,
                HttpStatusCode.UnprocessableContent,
                ErrorCode.COMMON_VALIDATION_FAILED,
                cancellationToken);

            await AssertFieldMessageAsync(
                factory,
                refused,
                ErrorCode.DELIVERY_PROOF_ASSET_TOO_LARGE,
                cancellationToken);
        }

        Assert.Empty(store.Saved);
    }

    [Fact]
    public async Task A_capture_missing_its_signature_or_its_photograph_is_refused()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new FakeAssetStore();

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, OutboundPorts.Replace(store));
        using var client = factory.CreateClient();

        var (driverToken, deliveryId) = await AssignedAsync(factory, client, cancellationToken);

        using (var noSignature = await ProofApi.CaptureAsync(
                   client, driverToken, deliveryId, cancellationToken, signature: null))
        {
            await FleetApi.AssertFailureAsync(
                noSignature,
                HttpStatusCode.UnprocessableContent,
                ErrorCode.COMMON_VALIDATION_FAILED,
                cancellationToken);
        }

        using (var noPhoto = await ProofApi.CaptureAsync(
                   client,
                   driverToken,
                   deliveryId,
                   cancellationToken,
                   signature: ProofApi.Png,
                   photos: []))
        {
            await FleetApi.AssertFailureAsync(
                noPhoto,
                HttpStatusCode.UnprocessableContent,
                ErrorCode.COMMON_VALIDATION_FAILED,
                cancellationToken);
        }

        Assert.Empty(store.Saved);
    }

    [Theory]
    [InlineData(null, 30.5234)]
    [InlineData(50.4501, null)]
    public async Task A_capture_missing_half_its_coordinates_is_refused_rather_than_placed_at_zero(
        double? latitude,
        double? longitude)
    {
        // 0 is a real coordinate, so a missing form value must reach the validator as null.
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new FakeAssetStore();

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, OutboundPorts.Replace(store));
        using var client = factory.CreateClient();

        var (driverToken, deliveryId) = await AssignedAsync(factory, client, cancellationToken);

        using var refused = await ProofApi.CaptureAsync(
            client,
            driverToken,
            deliveryId,
            cancellationToken,
            latitude: latitude,
            longitude: longitude,
            signature: ProofApi.Png);

        await FleetApi.AssertFailureAsync(
            refused,
            HttpStatusCode.UnprocessableContent,
            ErrorCode.COMMON_VALIDATION_FAILED,
            cancellationToken);

        Assert.Empty(store.Saved);
    }

    [Fact]
    public async Task A_store_that_will_not_write_takes_the_proof_back_so_it_can_be_captured_again()
    {
        // A failed save is a 500 and the committed proof row is removed, or every recapture would be refused.
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new FakeAssetStore
        {
            Failure = new InvalidOperationException("The object store is unreachable."),
        };

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, OutboundPorts.Replace(store));
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client,
            dispatcher,
            DeliveryApi.NewDelivery(driverId: driver.DriverId),
            cancellationToken);

        using (var failed = await ProofApi.CaptureAsync(
                   client, driver.Token, deliveryId, cancellationToken, signature: ProofApi.Png))
        {
            await FleetApi.AssertFailureAsync(
                failed,
                HttpStatusCode.InternalServerError,
                ErrorCode.COMMON_UNEXPECTED_ERROR,
                cancellationToken);
        }

        Assert.Empty(store.Saved);

        await using (var context = await factory.Database.ContextFactory
                         .CreateDbContextAsync(cancellationToken))
        {
            Assert.False(await context.ProofOfDeliveries
                .AsNoTracking()
                .AnyAsync(proof => proof.DeliveryId == deliveryId, cancellationToken));
            Assert.False(await context.Set<ProofAsset>().AsNoTracking().AnyAsync(cancellationToken));
        }

        store.Failure = null;

        await ProofApi.CaptureOkAsync(client, driver.Token, deliveryId, cancellationToken);

        var proof = await ProofAsync(client, dispatcher, deliveryId, cancellationToken);

        Assert.Equal(2, proof.GetProperty("assets").GetArrayLength());
        Assert.Equal(2, store.Saved.Count);
    }

    [Fact]
    public async Task A_store_that_cannot_even_mint_a_key_leaves_no_proof_behind()
    {
        // With no endpoint configured the store fails at NewKey, before the transaction: no row, no object.
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new FakeAssetStore
        {
            MintingFailure = new InvalidOperationException("Set ObjectStore__ServiceUrl."),
        };

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, OutboundPorts.Replace(store));
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client,
            dispatcher,
            DeliveryApi.NewDelivery(driverId: driver.DriverId),
            cancellationToken);

        using (var failed = await ProofApi.CaptureAsync(
                   client, driver.Token, deliveryId, cancellationToken, signature: ProofApi.Png))
        {
            await FleetApi.AssertFailureAsync(
                failed,
                HttpStatusCode.InternalServerError,
                ErrorCode.COMMON_UNEXPECTED_ERROR,
                cancellationToken);
        }

        Assert.Empty(store.Saved);

        await using var context = await factory.Database.ContextFactory
            .CreateDbContextAsync(cancellationToken);

        Assert.False(await context.ProofOfDeliveries
            .AsNoTracking()
            .AnyAsync(proof => proof.DeliveryId == deliveryId, cancellationToken));
    }

    [Theory]
    [InlineData(UserRole.Admin)]
    [InlineData(UserRole.Dispatcher)]
    [InlineData(UserRole.Driver)]
    public async Task Delivered_without_a_proof_or_a_note_is_refused_for_every_caller_alike(
        UserRole role)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new FakeAssetStore();

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, OutboundPorts.Replace(store));
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client,
            dispatcher,
            DeliveryApi.NewDelivery(driverId: driver.DriverId),
            cancellationToken);

        await MoveAsync(client, dispatcher, deliveryId, DeliveryStatus.InTransit, cancellationToken);

        var before = await DeliveryApi.EntriesAsync(client, dispatcher, deliveryId, cancellationToken);

        var token = role switch
        {
            UserRole.Driver => driver.Token,
            UserRole.Dispatcher => dispatcher,
            _ => await FleetApi.TokenAsync(factory, client, UserRole.Admin, cancellationToken),
        };

        foreach (var note in new string?[] { null, "   " })
        {
            using var refused = await DeliveryApi.ChangeStatusAsync(
                client, token, deliveryId, DeliveryStatus.Delivered, cancellationToken, note);

            await FleetApi.AssertFailureAsync(
                refused,
                HttpStatusCode.Conflict,
                ErrorCode.DELIVERY_PROOF_REQUIRED,
                cancellationToken);
        }

        Assert.Equal(
            nameof(DeliveryStatus.InTransit),
            await DeliveryApi.StatusAsync(client, dispatcher, deliveryId, cancellationToken));

        var after = await DeliveryApi.EntriesAsync(client, dispatcher, deliveryId, cancellationToken);

        Assert.Equal(before.Length, after.Length);
    }

    [Fact]
    public async Task Delivered_with_a_note_and_no_proof_succeeds_and_the_note_lands_on_the_entry()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new FakeAssetStore();

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, OutboundPorts.Replace(store));
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client, dispatcher, DeliveryApi.NewDelivery(), cancellationToken);

        await MoveAsync(client, dispatcher, deliveryId, DeliveryStatus.InTransit, cancellationToken);

        using var closed = await DeliveryApi.ChangeStatusAsync(
            client,
            dispatcher,
            deliveryId,
            DeliveryStatus.Delivered,
            cancellationToken,
            note: "Вручено особисто, фото немає");

        Assert.Equal(HttpStatusCode.OK, closed.StatusCode);

        var entry = await FleetApi.DataAsync(closed, cancellationToken);

        Assert.Equal(nameof(DeliveryStatus.Delivered), entry.GetProperty("newStatus").GetString());
        Assert.Equal("Вручено особисто, фото немає", entry.GetProperty("note").GetString());
    }

    [Fact]
    public async Task Delivered_with_a_proof_and_no_note_succeeds()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new FakeAssetStore();

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, OutboundPorts.Replace(store));
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client,
            dispatcher,
            DeliveryApi.NewDelivery(driverId: driver.DriverId),
            cancellationToken);

        await MoveAsync(client, driver.Token, deliveryId, DeliveryStatus.InTransit, cancellationToken);
        await ProofApi.CaptureOkAsync(client, driver.Token, deliveryId, cancellationToken);

        using var closed = await DeliveryApi.ChangeStatusAsync(
            client, driver.Token, deliveryId, DeliveryStatus.Delivered, cancellationToken);

        Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
    }

    [Fact]
    public async Task A_client_reads_the_proof_without_learning_who_captured_it()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new FakeAssetStore();

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, OutboundPorts.Replace(store));
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);
        var customer = await DeliveryApi.ClientAsync(client, dispatcher, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client,
            dispatcher,
            DeliveryApi.NewDelivery(driverId: driver.DriverId, clientId: customer.ClientId),
            cancellationToken);

        await ProofApi.CaptureOkAsync(client, driver.Token, deliveryId, cancellationToken);

        using (var read = await ProofApi.ReadAsync(client, customer.Token, deliveryId, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);

            var body = await read.Content.ReadAsStringAsync(cancellationToken);
            var view = JsonDocument.Parse(body).RootElement.GetProperty("data");

            Assert.Equal(JsonValueKind.Null, view.GetProperty("capturedByName").ValueKind);

            Assert.DoesNotContain("Шевченко", body, StringComparison.Ordinal);
            Assert.DoesNotContain("Тарас", body, StringComparison.Ordinal);

            Assert.Equal("Олена Петренко", view.GetProperty("recipientName").GetString());
            Assert.Equal(2, view.GetProperty("assets").GetArrayLength());
        }

        var seen = await ProofAsync(client, dispatcher, deliveryId, cancellationToken);

        Assert.Equal("Тарас Шевченко", seen.GetProperty("capturedByName").GetString());
    }

    [Fact]
    public async Task The_assigned_driver_reads_the_proof_and_is_told_no_capturer()
    {
        // Withheld by role, even though the driver is the capturer.
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new FakeAssetStore();

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, OutboundPorts.Replace(store));
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);
        var other = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client,
            dispatcher,
            DeliveryApi.NewDelivery(driverId: driver.DriverId),
            cancellationToken);

        await ProofApi.CaptureOkAsync(client, driver.Token, deliveryId, cancellationToken);

        using (var read = await ProofApi.ReadAsync(client, driver.Token, deliveryId, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);

            var view = await FleetApi.DataAsync(read, cancellationToken);

            Assert.Equal(JsonValueKind.Null, view.GetProperty("capturedByName").ValueKind);
            Assert.Equal("Олена Петренко", view.GetProperty("recipientName").GetString());
            Assert.Equal(2, view.GetProperty("assets").GetArrayLength());
        }

        using var refused = await ProofApi.ReadAsync(client, other.Token, deliveryId, cancellationToken);

        await FleetApi.AssertFailureAsync(
            refused,
            HttpStatusCode.NotFound,
            ErrorCode.COMMON_NOT_FOUND,
            cancellationToken);
    }

    [Fact]
    public async Task Another_clients_proof_is_not_found_rather_than_refused()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new FakeAssetStore();

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, OutboundPorts.Replace(store));
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);
        var owner = await DeliveryApi.ClientAsync(client, dispatcher, cancellationToken);
        var stranger = await DeliveryApi.ClientAsync(client, dispatcher, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client,
            dispatcher,
            DeliveryApi.NewDelivery(driverId: driver.DriverId, clientId: owner.ClientId),
            cancellationToken);

        await ProofApi.CaptureOkAsync(client, driver.Token, deliveryId, cancellationToken);

        using var refused = await ProofApi.ReadAsync(
            client, stranger.Token, deliveryId, cancellationToken);

        await FleetApi.AssertFailureAsync(
            refused,
            HttpStatusCode.NotFound,
            ErrorCode.COMMON_NOT_FOUND,
            cancellationToken);
    }

    [Fact]
    public async Task A_delivery_with_no_proof_yet_answers_the_same_not_found()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, OutboundPorts.Replace(new FakeAssetStore()));
        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client, dispatcher, DeliveryApi.NewDelivery(), cancellationToken);

        using var read = await ProofApi.ReadAsync(client, dispatcher, deliveryId, cancellationToken);

        await FleetApi.AssertFailureAsync(
            read,
            HttpStatusCode.NotFound,
            ErrorCode.COMMON_NOT_FOUND,
            cancellationToken);
    }

    private static async Task AssertFieldMessageAsync(
        ApiFactory factory,
        HttpResponseMessage response,
        ErrorCode code,
        CancellationToken cancellationToken)
    {
        using var scope = factory.Services.CreateScope();

        var localizer = scope.ServiceProvider
            .GetRequiredService<IStringLocalizer<DriveTrack.Web.Resources.ErrorMessages>>();

        var envelope = await FleetApi.ReadAsync(response, cancellationToken);

        // Read as values: the encoder escapes Cyrillic to \u sequences in the raw JSON.
        var messages = envelope.GetProperty("error")
            .GetProperty("fields")
            .EnumerateObject()
            .SelectMany(field => field.Value.EnumerateArray())
            .Select(message => message.GetString())
            .ToArray();

        Assert.Contains(localizer[code.ToString()].Value, messages);

        Assert.DoesNotContain(localizer[nameof(ErrorCode.COMMON_VALIDATION_FAILED)].Value, messages);
    }

    private static async Task<(string Token, int DeliveryId)> AssignedAsync(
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

        return (driver.Token, deliveryId);
    }

    private static async Task<JsonElement> ProofAsync(
        HttpClient client,
        string token,
        int deliveryId,
        CancellationToken cancellationToken)
    {
        using var response = await ProofApi.ReadAsync(client, token, deliveryId, cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return await FleetApi.DataAsync(response, cancellationToken);
    }

    private static async Task MoveAsync(
        HttpClient client,
        string token,
        int deliveryId,
        DeliveryStatus status,
        CancellationToken cancellationToken,
        string? note = null)
    {
        using var response = await DeliveryApi.ChangeStatusAsync(
            client, token, deliveryId, status, cancellationToken, note);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
