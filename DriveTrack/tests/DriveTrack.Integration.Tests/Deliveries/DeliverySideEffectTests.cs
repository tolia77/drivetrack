using System.Net;
using System.Text.Json;
using DriveTrack.Application.Deliveries;
using DriveTrack.Application.Deliveries.SideEffects;
using DriveTrack.Application.Notifications;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Domain.Drivers;
using DriveTrack.Domain.Notifications;
using DriveTrack.Infrastructure.SideEffects;
using DriveTrack.Integration.Tests.Persistence;
using DriveTrack.Integration.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace DriveTrack.Integration.Tests.Deliveries;

public class DeliverySideEffectTests(PostgresFixture postgres)
{
    private static readonly (double Latitude, double Longitude) Pickup = (50.4501, 30.5234);

    private static readonly (double Latitude, double Longitude) Dropoff = (49.8397, 24.0297);

    [Fact]
    public async Task A_created_delivery_answers_without_an_address_and_carries_one_afterwards()
    {
        // The response names no address: awaiting the geocoder would break the non-blocking promise.
        var cancellationToken = TestContext.Current.CancellationToken;

        var geocoder = new FakeGeocoder { Address = "Київ, Хрещатик, 1" };
        var sender = new FakeEmailSender();

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, OutboundPorts.Replace(geocoder, sender));

        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        int deliveryId;

        using (var response = await FleetApi.SendAsync(
                   client,
                   HttpMethod.Post,
                   "/api/deliveries",
                   dispatcher,
                   DeliveryApi.NewDelivery(),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var created = await FleetApi.DataAsync(response, cancellationToken);

            deliveryId = created.GetProperty("id").GetInt32();

            Assert.Equal(JsonValueKind.Null, created.GetProperty("pickup").GetProperty("address").ValueKind);
            Assert.Equal(JsonValueKind.Null, created.GetProperty("dropoff").GetProperty("address").ValueKind);
        }

        await OutboundPorts.DrainAsync(factory, cancellationToken);

        var delivery = await ReadAsync(client, dispatcher, deliveryId, cancellationToken);

        Assert.Equal("Київ, Хрещатик, 1", Address(delivery, "pickup"));
        Assert.Equal("Київ, Хрещатик, 1", Address(delivery, "dropoff"));

        // Read from storage: LocationView carries only the address, so the timestamp is invisible over HTTP.
        var stored = await StoredAsync(factory, deliveryId, cancellationToken);

        Assert.NotNull(stored.PickupLocation.AddressResolvedAt);
        Assert.NotNull(stored.DropoffLocation.AddressResolvedAt);

        Assert.Equal(TimeSpan.Zero, stored.PickupLocation.AddressResolvedAt.Value.Offset);
        Assert.Equal(TimeSpan.Zero, stored.DropoffLocation.AddressResolvedAt.Value.Offset);

        Assert.Equal(new[] { Pickup, Dropoff }, geocoder.Described);
    }

    [Fact]
    public async Task A_geocoder_that_throws_leaves_the_delivery_exactly_as_it_was()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var geocoder = new FakeGeocoder
        {
            Failure = new HttpRequestException("The geocoding service could not be reached."),
        };

        var sender = new FakeEmailSender();

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, OutboundPorts.Replace(geocoder, sender));

        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client, dispatcher, DeliveryApi.NewDelivery(), cancellationToken);

        await OutboundPorts.DrainAsync(factory, cancellationToken);

        var delivery = await ReadAsync(client, dispatcher, deliveryId, cancellationToken);

        Assert.Null(Address(delivery, "pickup"));
        Assert.Null(Address(delivery, "dropoff"));

        Assert.Equal(
            Pickup.Latitude,
            delivery.GetProperty("pickup").GetProperty("point").GetProperty("latitude").GetDouble());

        Assert.Empty(await AttemptsAsync(factory, cancellationToken));
    }

    [Fact]
    public async Task A_geocoder_that_finds_nothing_leaves_the_address_null()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var geocoder = new FakeGeocoder { Address = null };
        var sender = new FakeEmailSender();

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, OutboundPorts.Replace(geocoder, sender));

        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client, dispatcher, DeliveryApi.NewDelivery(), cancellationToken);

        await OutboundPorts.DrainAsync(factory, cancellationToken);

        var delivery = await ReadAsync(client, dispatcher, deliveryId, cancellationToken);

        Assert.Null(Address(delivery, "pickup"));
        Assert.Null(Address(delivery, "dropoff"));

        Assert.Equal(new[] { Pickup, Dropoff }, geocoder.Described);
    }

    [Fact]
    public async Task An_address_longer_than_the_column_is_stored_truncated_rather_than_lost()
    {
        // The address columns hold 500 characters; an untruncated reply would fail the commit.
        var cancellationToken = TestContext.Current.CancellationToken;

        var reply = new string('я', 600);
        var geocoder = new FakeGeocoder { Address = reply };
        var sender = new FakeEmailSender();

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, OutboundPorts.Replace(geocoder, sender));

        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client, dispatcher, DeliveryApi.NewDelivery(), cancellationToken);

        await OutboundPorts.DrainAsync(factory, cancellationToken);

        var stored = await StoredAsync(factory, deliveryId, cancellationToken);

        Assert.NotNull(stored.PickupLocation.Address);
        Assert.Equal(500, stored.PickupLocation.Address.Length);
        Assert.StartsWith(stored.PickupLocation.Address, reply, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_whitespace_only_reply_leaves_the_address_null()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var geocoder = new FakeGeocoder { Address = "   " };
        var sender = new FakeEmailSender();

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, OutboundPorts.Replace(geocoder, sender));

        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client, dispatcher, DeliveryApi.NewDelivery(), cancellationToken);

        await OutboundPorts.DrainAsync(factory, cancellationToken);

        var stored = await StoredAsync(factory, deliveryId, cancellationToken);

        Assert.Null(stored.PickupLocation.Address);
        Assert.Null(stored.PickupLocation.AddressResolvedAt);
        Assert.Null(stored.DropoffLocation.Address);

        Assert.Equal(new[] { Pickup, Dropoff }, geocoder.Described);
    }

    [Fact]
    public async Task An_edit_re_requests_the_point_that_moved_and_only_that_one()
    {
        // Clearing both addresses on every edit would pass everything else while doubling geocoder traffic.
        var cancellationToken = TestContext.Current.CancellationToken;

        var geocoder = new FakeGeocoder { Address = "Київ, Хрещатик, 1" };
        var sender = new FakeEmailSender();

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, OutboundPorts.Replace(geocoder, sender));

        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client, dispatcher, DeliveryApi.NewDelivery(), cancellationToken);

        await OutboundPorts.DrainAsync(factory, cancellationToken);

        Assert.Equal(2, geocoder.Described.Count);

        geocoder.Address = "Львів, площа Ринок, 1";

        var moved = (Latitude: 50.5000, Longitude: 30.6000);

        using (var response = await FleetApi.SendAsync(
                   client,
                   HttpMethod.Put,
                   $"/api/deliveries/{deliveryId}",
                   dispatcher,
                   new
                   {
                       pickup = new { latitude = moved.Latitude, longitude = moved.Longitude },
                       dropoff = new { latitude = Dropoff.Latitude, longitude = Dropoff.Longitude },
                       packageDetails = "Одна палета",
                       packageWeightKg = 12.5m,
                   },
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        await OutboundPorts.DrainAsync(factory, cancellationToken);

        var delivery = await ReadAsync(client, dispatcher, deliveryId, cancellationToken);

        Assert.Equal("Львів, площа Ринок, 1", Address(delivery, "pickup"));

        Assert.Equal("Київ, Хрещатик, 1", Address(delivery, "dropoff"));

        Assert.Equal(3, geocoder.Described.Count);
        Assert.Equal(moved, geocoder.Described[2]);
    }

    [Fact]
    public async Task One_point_the_geocoder_cannot_place_does_not_discard_the_other()
    {
        // Fails exactly one point: with everything failing, abandoning both would look identical.
        var cancellationToken = TestContext.Current.CancellationToken;

        var geocoder = new FakeGeocoder
        {
            Address = "Київ, Хрещатик, 1",
            FailsFor = (latitude, longitude) =>
                (latitude, longitude) == (Dropoff.Latitude, Dropoff.Longitude),
        };

        var sender = new FakeEmailSender();

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, OutboundPorts.Replace(geocoder, sender));

        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client, dispatcher, DeliveryApi.NewDelivery(), cancellationToken);

        await OutboundPorts.DrainAsync(factory, cancellationToken);

        var delivery = await ReadAsync(client, dispatcher, deliveryId, cancellationToken);

        Assert.Equal("Київ, Хрещатик, 1", Address(delivery, "pickup"));
        Assert.Null(Address(delivery, "dropoff"));
    }

    [Fact]
    public async Task A_point_moved_while_its_lookup_was_in_flight_keeps_no_address()
    {
        // The write scope reloads and refuses an address whose coordinates changed since the lookup.
        var cancellationToken = TestContext.Current.CancellationToken;

        var gate = new TaskCompletionSource();

        var geocoder = new FakeGeocoder { Address = "Київ, Хрещатик, 1", Gate = gate };
        var sender = new FakeEmailSender();

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, OutboundPorts.Replace(geocoder, sender));

        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client, dispatcher, DeliveryApi.NewDelivery(), cancellationToken);

        // Held inside the geocoder with the original answer in hand, so the race is forced.
        await geocoder.Arrived.Task.WaitAsync(cancellationToken);

        // Different from the held job's answer, so the two can be told apart below.
        geocoder.Address = "Львів, площа Ринок, 1";

        var moved = (Latitude: 50.5000, Longitude: 30.6000);

        using (var response = await FleetApi.SendAsync(
                   client,
                   HttpMethod.Put,
                   $"/api/deliveries/{deliveryId}",
                   dispatcher,
                   new
                   {
                       pickup = new { latitude = moved.Latitude, longitude = moved.Longitude },
                       dropoff = new { latitude = Dropoff.Latitude, longitude = Dropoff.Longitude },
                       packageDetails = "Одна палета",
                       packageWeightKg = 12.5m,
                   },
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        gate.SetResult();

        await OutboundPorts.DrainAsync(factory, cancellationToken);

        var delivery = await ReadAsync(client, dispatcher, deliveryId, cancellationToken);

        // Without the runner's coordinate check this would be the old point's street.
        var point = delivery.GetProperty("pickup").GetProperty("point");

        Assert.Equal(moved.Latitude, point.GetProperty("latitude").GetDouble(), 6);
        Assert.Equal(moved.Longitude, point.GetProperty("longitude").GetDouble(), 6);

        Assert.Equal("Львів, площа Ринок, 1", Address(delivery, "pickup"));

        Assert.Contains(moved, geocoder.Described);
    }

    [Fact]
    public async Task A_job_that_fails_outright_does_not_stop_the_ones_behind_it()
    {
        // Storage failures escape the runner; one must cost one job, not stop the worker loop.
        var cancellationToken = TestContext.Current.CancellationToken;

        var geocoder = new FakeGeocoder { Address = "Київ, Хрещатик, 1" };
        var sender = new FakeEmailSender();
        var runner = new FailFirstRunner();

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString,
            cancellationToken,
            services =>
            {
                OutboundPorts.Replace(geocoder, sender)(services);

                // Last, so it wins the resolve over the real runner it wraps.
                services.AddSingleton<IDeliverySideEffectRunner>(provider =>
                    runner.Wrapping(ActivatorUtilities.CreateInstance<DeliverySideEffectRunner>(provider)));
            });

        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        await DeliveryApi.PostAsync(client, dispatcher, DeliveryApi.NewDelivery(), cancellationToken);

        await OutboundPorts.DrainAsync(factory, cancellationToken);

        Assert.Equal(1, runner.Failed);

        // The second is queued after the loop has already met an exception it did not expect.
        var second = await DeliveryApi.PostAsync(
            client, dispatcher, DeliveryApi.NewDelivery(), cancellationToken);

        await OutboundPorts.DrainAsync(factory, cancellationToken);

        var delivery = await ReadAsync(client, dispatcher, second, cancellationToken);

        // Remove the worker's catch and this is null: the reader died with the first job.
        Assert.Equal("Київ, Хрещатик, 1", Address(delivery, "pickup"));
    }

    // Stands in for storage failures: fake ports can't reach the worker's catch, since the runner absorbs them.
    private sealed class FailFirstRunner : IDeliverySideEffectRunner
    {
        private IDeliverySideEffectRunner? _inner;
        private int _failed;

        public int Failed => Volatile.Read(ref _failed);

        public IDeliverySideEffectRunner Wrapping(IDeliverySideEffectRunner inner)
        {
            _inner = inner;

            return this;
        }

        public Task RunAsync(DeliverySideEffectJob job, CancellationToken cancellationToken)
        {
            if (Interlocked.CompareExchange(ref _failed, 1, 0) == 0)
            {
                throw new InvalidOperationException("This job could not be performed.");
            }

            return _inner!.RunAsync(job, cancellationToken);
        }
    }

    [Fact]
    public async Task A_job_that_hangs_is_abandoned_at_its_deadline_and_the_next_one_runs()
    {
        // Per-job deadline: a hung job, such as a silent SMTP relay, must not hold the single reader.
        var cancellationToken = TestContext.Current.CancellationToken;

        var geocoder = new FakeGeocoder { Address = "Київ, Хрещатик, 1" };
        var sender = new FakeEmailSender();
        var runner = new HangFirstRunner();

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString,
            cancellationToken,
            services =>
            {
                OutboundPorts.Replace(geocoder, sender)(services);

                services.AddSingleton<IDeliverySideEffectRunner>(provider =>
                    runner.Wrapping(ActivatorUtilities.CreateInstance<DeliverySideEffectRunner>(provider)));

                services.Configure<DeliverySideEffectWorkerOptions>(
                    options => options.JobTimeout = TimeSpan.FromMilliseconds(500));
            });

        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        // Both queued before anything drains, so the second really is waiting behind the hung one.
        await DeliveryApi.PostAsync(client, dispatcher, DeliveryApi.NewDelivery(), cancellationToken);

        var second = await DeliveryApi.PostAsync(
            client, dispatcher, DeliveryApi.NewDelivery(), cancellationToken);

        await OutboundPorts.DrainAsync(factory, cancellationToken);

        // The hung job was released by the deadline, not by the host stopping.
        Assert.True(runner.Abandoned);

        var delivery = await ReadAsync(client, dispatcher, second, cancellationToken);

        Assert.Equal("Київ, Хрещатик, 1", Address(delivery, "pickup"));
    }

    private sealed class HangFirstRunner : IDeliverySideEffectRunner
    {
        private IDeliverySideEffectRunner? _inner;
        private int _started;
        private int _abandoned;

        public bool Abandoned => Volatile.Read(ref _abandoned) == 1;

        public IDeliverySideEffectRunner Wrapping(IDeliverySideEffectRunner inner)
        {
            _inner = inner;

            return this;
        }

        public async Task RunAsync(DeliverySideEffectJob job, CancellationToken cancellationToken)
        {
            if (Interlocked.CompareExchange(ref _started, 1, 0) == 0)
            {
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                }
                finally
                {
                    Volatile.Write(ref _abandoned, cancellationToken.IsCancellationRequested ? 1 : 0);
                }
            }

            await _inner!.RunAsync(job, cancellationToken);
        }
    }

    [Fact]
    public async Task A_status_change_emails_the_client_and_records_the_attempt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var geocoder = new FakeGeocoder();
        var sender = new FakeEmailSender();

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, OutboundPorts.Replace(geocoder, sender));

        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var customer = await DeliveryApi.ClientAsync(client, dispatcher, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client,
            dispatcher,
            DeliveryApi.NewDelivery(clientId: customer.ClientId),
            cancellationToken);

        using (var response = await DeliveryApi.ChangeStatusAsync(
                   client, dispatcher, deliveryId, DeliveryStatus.InTransit, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        await OutboundPorts.DrainAsync(factory, cancellationToken);

        var message = Assert.Single(sender.Sent);

        Assert.Equal(customer.Email, message.Recipient);

        Assert.Contains("У дорозі", message.Body, StringComparison.Ordinal);
        Assert.Contains("Очікує", message.Body, StringComparison.Ordinal);
        Assert.False(string.IsNullOrWhiteSpace(message.Subject));

        var attempt = Assert.Single(await AttemptsAsync(factory, cancellationToken));

        Assert.Equal(deliveryId, attempt.DeliveryId);
        Assert.Equal(NotificationKind.StatusChange, attempt.Kind);
        Assert.Equal(customer.Email, attempt.Recipient);
        Assert.Equal(NotificationOutcome.Sent, attempt.Outcome);
        Assert.Null(attempt.Error);

        Assert.Equal(TimeSpan.Zero, attempt.AttemptedAt.Offset);
    }

    [Fact]
    public async Task A_send_that_throws_is_recorded_and_the_status_change_still_stands()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        // Past the column's 1000 characters, so truncation is exercised.
        var reason = new string('я', 1500);

        var geocoder = new FakeGeocoder();
        var sender = new FakeEmailSender { Failure = new InvalidOperationException(reason) };

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, OutboundPorts.Replace(geocoder, sender));

        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var customer = await DeliveryApi.ClientAsync(client, dispatcher, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client,
            dispatcher,
            DeliveryApi.NewDelivery(clientId: customer.ClientId),
            cancellationToken);

        using (var response = await DeliveryApi.ChangeStatusAsync(
                   client, dispatcher, deliveryId, DeliveryStatus.InTransit, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        await OutboundPorts.DrainAsync(factory, cancellationToken);

        Assert.Equal(
            nameof(DeliveryStatus.InTransit),
            await DeliveryApi.StatusAsync(client, dispatcher, deliveryId, cancellationToken));

        Assert.Empty(sender.Sent);

        var attempt = Assert.Single(await AttemptsAsync(factory, cancellationToken));

        Assert.Equal(NotificationOutcome.Failed, attempt.Outcome);
        Assert.Equal(customer.Email, attempt.Recipient);
        Assert.NotNull(attempt.Error);
        Assert.Equal(1000, attempt.Error!.Length);
        Assert.StartsWith("яяя", attempt.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_delivery_with_no_client_sends_nothing_and_records_nothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var geocoder = new FakeGeocoder();
        var sender = new FakeEmailSender();

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, OutboundPorts.Replace(geocoder, sender));

        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client, dispatcher, DeliveryApi.NewDelivery(), cancellationToken);

        using (var response = await DeliveryApi.ChangeStatusAsync(
                   client, dispatcher, deliveryId, DeliveryStatus.InTransit, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        await OutboundPorts.DrainAsync(factory, cancellationToken);

        Assert.Empty(sender.Sent);
        Assert.Empty(await AttemptsAsync(factory, cancellationToken));
    }

    [Fact]
    public async Task A_driver_advancing_their_own_delivery_notifies_exactly_as_dispatch_does()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var geocoder = new FakeGeocoder();
        var sender = new FakeEmailSender();

        await using var factory = await FleetApi.CreateAsync(
            postgres.ConnectionString, cancellationToken, OutboundPorts.Replace(geocoder, sender));

        using var client = factory.CreateClient();

        var dispatcher = await DeliveryApi.DispatcherAsync(factory, client, cancellationToken);
        var driver = await DeliveryApi.DriverAsync(client, dispatcher, vehicleId: null, cancellationToken);
        var customer = await DeliveryApi.ClientAsync(client, dispatcher, cancellationToken);

        var deliveryId = await DeliveryApi.PostAsync(
            client,
            dispatcher,
            DeliveryApi.NewDelivery(driverId: driver.DriverId, clientId: customer.ClientId),
            cancellationToken);

        using (var response = await DeliveryApi.ChangeStatusAsync(
                   client, driver.Token, deliveryId, DeliveryStatus.InTransit, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        await OutboundPorts.DrainAsync(factory, cancellationToken);

        var message = Assert.Single(sender.Sent);

        Assert.Equal(customer.Email, message.Recipient);

        var attempt = Assert.Single(await AttemptsAsync(factory, cancellationToken));

        Assert.Equal(NotificationOutcome.Sent, attempt.Outcome);
        Assert.Equal(customer.Email, attempt.Recipient);
    }

    private static async Task<IReadOnlyList<NotificationAttempt>> AttemptsAsync(
        ApiFactory factory,
        CancellationToken cancellationToken)
    {
        await using var unitOfWork = await factory.Database.UnitOfWorkFactory
            .CreateAsync(cancellationToken);

        return (await unitOfWork.NotificationAttempts.ListAsync(
            new ListNotificationAttemptsQuery(0, ListNotificationAttemptsQueryValidator.MaximumLimit),
            sort: null,
            cancellationToken)).Items;
    }

    private static async Task<JsonElement> ReadAsync(
        HttpClient client,
        string dispatcherToken,
        int deliveryId,
        CancellationToken cancellationToken)
    {
        using var response = await FleetApi.SendAsync(
            client,
            HttpMethod.Get,
            $"/api/deliveries/{deliveryId}",
            dispatcherToken,
            body: null,
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return await FleetApi.DataAsync(response, cancellationToken);
    }

    private static string? Address(JsonElement delivery, string point) =>
        delivery.GetProperty(point).GetProperty("address").GetString();

    private static async Task<Delivery> StoredAsync(
        ApiFactory factory,
        int deliveryId,
        CancellationToken cancellationToken)
    {
        await using var unitOfWork = await factory.Database.UnitOfWorkFactory
            .CreateAsync(cancellationToken);

        var delivery = await unitOfWork.Deliveries.GetByIdAsync(deliveryId, cancellationToken);

        return Assert.IsType<Delivery>(delivery);
    }
}
