using DriveTrack.Application.Abstractions.Outbound;
using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Application.Notifications;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Common;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Domain.Notifications;

namespace DriveTrack.Application.Deliveries.SideEffects;

// Each job opens its own scope; the address job opens two so no transaction is held across the
// geocoder call. Geocoder and send failures are absorbed; storage failures escape for the worker to log.
public sealed class DeliverySideEffectRunner(
    IUnitOfWorkFactory unitOfWorkFactory,
    IGeocoder geocoder,
    IEmailSender emailSender,
    TimeProvider timeProvider) : IDeliverySideEffectRunner
{
    // Truncated rather than failing the insert: a clipped record beats no record.
    internal const int ErrorMaximumLength = 1000;

    // Truncated for the same reason: a geocoder reply can be longer than the column.
    internal const int AddressMaximumLength = 500;

    public Task RunAsync(DeliverySideEffectJob job, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);

        // Throw on an unknown job type, so a new kind can't silently complete having done nothing.
        return job switch
        {
            ResolveAddressesJob resolve =>
                ResolveAddressesAsync(resolve.DeliveryId, cancellationToken),
            StatusChangedJob statusChanged =>
                NotifyStatusChangedAsync(statusChanged, cancellationToken),
            _ => throw new ArgumentOutOfRangeException(
                nameof(job),
                job.GetType().Name,
                "No side effect is defined for this kind."),
        };
    }

    // Read, geocode, write as separate steps: no transaction spans the network calls, and the write
    // reloads the row because a point may have moved meanwhile.
    private async Task ResolveAddressesAsync(int deliveryId, CancellationToken cancellationToken)
    {
        Location pickup;
        Location dropoff;

        await using (var read = await unitOfWorkFactory.CreateAsync(cancellationToken))
        {
            var delivery = await read.Deliveries.GetByIdAsync(deliveryId, cancellationToken);

            if (delivery is null)
            {
                return;
            }

            pickup = delivery.PickupLocation;
            dropoff = delivery.DropoffLocation;
        }

        var pickupAddress = await DescribeAsync(pickup, cancellationToken);
        var dropoffAddress = await DescribeAsync(dropoff, cancellationToken);

        if (pickupAddress is null && dropoffAddress is null)
        {
            return;
        }

        await using var write = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var current = await write.Deliveries.GetByIdAsync(deliveryId, cancellationToken);

        if (current is null)
        {
            return;
        }

        var changed = false;

        if (Filled(current.PickupLocation, pickup, pickupAddress) is { } filledPickup)
        {
            current.PickupLocation = filledPickup;
            changed = true;
        }

        if (Filled(current.DropoffLocation, dropoff, dropoffAddress) is { } filledDropoff)
        {
            current.DropoffLocation = filledDropoff;
            changed = true;
        }

        if (!changed)
        {
            return;
        }

        await write.CommitAsync(cancellationToken);
    }

    // Caught per point and for every exception: one failed lookup must not discard the other's answer,
    // and the address is only a cache.
    private async Task<string?> DescribeAsync(Location location, CancellationToken cancellationToken)
    {
        if (location.Address is not null)
        {
            return null;
        }

        try
        {
            var address = await geocoder.DescribeAsync(
                location.Latitude,
                location.Longitude,
                cancellationToken);

            return string.IsNullOrWhiteSpace(address) ? null : address.Trim();
        }
        catch (Exception)
        {
            return null;
        }
    }

    // Fill only if the coordinates are still the ones looked up and no address has appeared since.
    private Location? Filled(Location stored, Location geocoded, string? address)
    {
        if (address is null || stored.Address is not null)
        {
            return null;
        }

        if (stored.Latitude != geocoded.Latitude || stored.Longitude != geocoded.Longitude)
        {
            return null;
        }

        return stored with
        {
            Address = Truncate(address, AddressMaximumLength),
            AddressResolvedAt = timeProvider.GetUtcNow(),
        };
    }

    // Sent is recorded as well as Failed, so "no row" never means "it worked".
    private async Task NotifyStatusChangedAsync(
        StatusChangedJob job,
        CancellationToken cancellationToken)
    {
        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var delivery = await unitOfWork.Deliveries.GetByIdAsync(job.DeliveryId, cancellationToken);

        if (delivery?.ClientId is not { } clientId)
        {
            return;
        }

        var account = await unitOfWork.Users.FindByClientIdAsync(clientId, cancellationToken);

        if (account is null)
        {
            return;
        }

        var attempt = new NotificationAttempt
        {
            DeliveryId = delivery.Id,
            Kind = NotificationKind.StatusChange,
            Recipient = account.Email,

            AttemptedAt = timeProvider.GetUtcNow(),
            Outcome = NotificationOutcome.Sent,
        };

        try
        {
            await emailSender.SendAsync(
                StatusChangeEmail.For(account.Email, delivery.DropoffLocation, job.Previous, job.Next),
                cancellationToken);
        }
        catch (Exception exception)
        {
            // Any transport exception counts as a failed attempt; the status change stays.
            attempt.Outcome = NotificationOutcome.Failed;
            attempt.Error = Truncate(exception.Message, ErrorMaximumLength);
        }

        unitOfWork.NotificationAttempts.Add(attempt);

        // Not the send's token: an attempt abandoned by cancellation is exactly the one to record.
        await unitOfWork.CommitAsync(CancellationToken.None);
    }

    private static string Truncate(string value, int maximumLength) =>
        value.Length <= maximumLength ? value : value[..maximumLength];
}
