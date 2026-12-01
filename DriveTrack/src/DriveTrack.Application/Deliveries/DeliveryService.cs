using DriveTrack.Application.Abstractions.Outbound;
using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Application.Authorization;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Application.Common.Locations;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Application.Deliveries.SideEffects;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Common;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Domain.Drivers;
using FluentValidation;

namespace DriveTrack.Application.Deliveries;

// Every method calls IAccessGuard inline: the guard coverage gate inspects each method's own IL.
// RequireRole(Dispatcher) also admits an admin; DeleteAsync alone requires Admin.
public sealed class DeliveryService(
    IUnitOfWorkFactory unitOfWorkFactory,
    IAccessGuard accessGuard,
    ICurrentUser currentUser,
    TimeProvider timeProvider,
    IGeocoder geocoder,
    IDeliverySideEffects sideEffects,
    IValidator<ListDeliveriesQuery> listValidator,
    IValidator<CreateDeliveryCommand> createValidator,
    IValidator<RequestDeliveryCommand> requestValidator,
    IValidator<UpdateDeliveryCommand> updateValidator,
    IValidator<ChangeDeliveryStatusCommand> statusValidator,
    IValidator<AddDeliveryNoteCommand> noteValidator,
    IValidator<SearchPlacesQuery> searchValidator) : IDeliveryService
{
    public async Task<Paged<DeliverySummary>> ListAsync(
        ListDeliveriesQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        accessGuard.RequireRole(UserRole.Dispatcher);

        var scope = accessGuard.RequireScope();

        await listValidator.EnsureValidAsync(query, cancellationToken);

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var page = await unitOfWork.Deliveries.ListAsync(scope, Criteria(query), cancellationToken);

        return page.Map(row => Summary(
            row.Delivery,
            Party(row.Delivery.DriverId?.Value, row.DriverName),
            Party(row.Delivery.ClientId?.Value, row.ClientName)));
    }

    public async Task<Paged<AssignedDeliverySummary>> ListMineAsync(
        ListDeliveriesQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var scope = accessGuard.RequireScope();

        await listValidator.EnsureValidAsync(query, cancellationToken);

        // Sorting or filtering by the other party's name would disclose it, so those are refused or dropped.
        if (ListSort.Parse<DeliverySort>(query.Sort) is DeliverySort.Driver or DeliverySort.Client)
        {
            throw new Common.Errors.ValidationException(
                ErrorCode.COMMON_VALIDATION_FAILED,
                "The own-deliveries list cannot be sorted by a counterparty's name.",
                [new FieldError(nameof(ListDeliveriesQuery.Sort), nameof(ErrorCode.COMMON_SORT_INVALID))]);
        }

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var page = await unitOfWork.Deliveries.ListAsync(
            scope,
            Criteria(query with { Driver = null, Client = null }),
            cancellationToken);

        return page.Map(row => Assigned(row.Delivery));
    }

    public async Task<IReadOnlyList<AssignedDeliverySummary>> ListAllMineAsync(
        CancellationToken cancellationToken)
    {
        var scope = accessGuard.RequireScope();

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var deliveries = await unitOfWork.Deliveries.ListVisibleAsync(scope, cancellationToken);

        return [.. deliveries.Select(Assigned)];
    }

    public async Task<DeliverySummary> GetAsync(int id, CancellationToken cancellationToken)
    {
        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var delivery = await unitOfWork.Deliveries.GetByIdAsync(id, cancellationToken);

        accessGuard.RequireRole(UserRole.Dispatcher);

        if (delivery is null)
        {
            throw NotFoundException.For("delivery", id);
        }

        var parties = await PartiesAsync(unitOfWork, [delivery], cancellationToken);

        return Summary(delivery, parties);
    }

    public async Task<AssignedDeliverySummary> GetMineAsync(int id, CancellationToken cancellationToken)
    {
        var scope = accessGuard.RequireScope();

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var delivery = await unitOfWork.Deliveries.FindVisibleAsync(id, scope, cancellationToken);

        if (delivery is null)
        {
            throw NotFoundException.For("delivery", id);
        }

        return Assigned(delivery);
    }

    public async Task<IReadOnlyList<DeliverySummary>> ListByIdsAsync(
        IReadOnlyCollection<int> ids,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);

        accessGuard.RequireRole(UserRole.Dispatcher);

        var scope = accessGuard.RequireScope();

        // After the guard, so an empty list cannot skip it.
        if (ids.Count == 0)
        {
            return [];
        }

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var deliveries = await unitOfWork.Deliveries.ListByIdsAsync(scope, ids, cancellationToken);

        var parties = await PartiesAsync(unitOfWork, deliveries, cancellationToken);

        return [.. deliveries.Select(delivery => Summary(delivery, parties))];
    }

    public async Task<DeliverySummary> CreateAsync(
        CreateDeliveryCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        accessGuard.RequireRole(UserRole.Dispatcher);

        await createValidator.EnsureValidAsync(command, cancellationToken);

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var driverId = await ResolveDriverAsync(unitOfWork, command.DriverId, cancellationToken);
        var clientId = await ResolveClientAsync(unitOfWork, command.ClientId, cancellationToken);

        await DeliveryCapacity.EnsureDeliveryFitsAsync(
            unitOfWork,
            driverId,
            command.PackageWeightKg,
            cancellationToken);

        var delivery = new Delivery
        {
            ClientId = clientId,
            DriverId = driverId,

            PickupLocation = Point(command.Pickup!),
            DropoffLocation = Point(command.Dropoff!),
            PackageDetails = command.PackageDetails!.Trim(),
            PackageWeightKg = command.PackageWeightKg,
            DeliveryNotes = Blank(command.DeliveryNotes),
            WindowEarliestAt = Utc(command.WindowEarliestAt),
            WindowLatestAt = Utc(command.WindowLatestAt),

            CreatedAt = timeProvider.GetUtcNow(),
        };

        unitOfWork.Deliveries.Add(delivery);

        var parties = await PartiesAsync(unitOfWork, [delivery], cancellationToken);

        await unitOfWork.CommitAsync(cancellationToken);

        // Queued after the commit and not awaited: address resolution must not delay the response.
        sideEffects.ResolveAddresses(delivery.Id);

        return Summary(delivery, parties);
    }

    public async Task<AssignedDeliverySummary> RequestAsync(
        RequestDeliveryCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        // The client comes from the guard, never the command, so a client cannot request for someone else.
        // A null answer (dispatch or admin) is refused; they open deliveries through CreateAsync.
        var clientId = accessGuard.RequireDeliveryComposer()
            ?? throw new ForbiddenException(
                ErrorCode.AUTH_FORBIDDEN,
                "The caller composes deliveries for a client other than themselves and has no "
                    + "client row of their own to attach a request to.");

        await requestValidator.EnsureValidAsync(command, cancellationToken);

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        // A token outlives a deleted client row, and inserting on it would be an FK violation (a 500).
        // AUTH_UNAUTHENTICATED so the session-expiry flow sends the caller to sign in again.
        var requester = await unitOfWork.Clients.GetByIdAsync(clientId, cancellationToken)
            ?? throw new ForbiddenException(
                ErrorCode.AUTH_UNAUTHENTICATED,
                "The client row behind these credentials no longer exists, so a delivery cannot be "
                    + "attached to it.");

        var delivery = new Delivery
        {
            ClientId = requester.Id,

            PickupLocation = Point(command.Pickup!),
            DropoffLocation = Point(command.Dropoff!),
            PackageDetails = command.PackageDetails!.Trim(),
            PackageWeightKg = command.PackageWeightKg,
            DeliveryNotes = Blank(command.DeliveryNotes),

            CreatedAt = timeProvider.GetUtcNow(),
        };

        unitOfWork.Deliveries.Add(delivery);

        await unitOfWork.CommitAsync(cancellationToken);

        sideEffects.ResolveAddresses(delivery.Id);

        return Assigned(delivery);
    }

    public async Task<DeliverySummary> UpdateAsync(
        int id,
        UpdateDeliveryCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var delivery = await unitOfWork.Deliveries.GetByIdAsync(id, cancellationToken);

        accessGuard.RequireRole(UserRole.Dispatcher);

        if (delivery is null)
        {
            throw NotFoundException.For("delivery", id);
        }

        var merged = command.MergedOnto(delivery);

        await updateValidator.EnsureValidAsync(merged, cancellationToken);

        var driverId = await ResolveDriverAsync(unitOfWork, merged.DriverId.Value, cancellationToken);
        var clientId = await ResolveClientAsync(unitOfWork, merged.ClientId.Value, cancellationToken);

        await DeliveryCapacity.EnsureDeliveryFitsAsync(
            unitOfWork,
            driverId,
            merged.PackageWeightKg.Value,
            cancellationToken);

        delivery.DriverId = driverId;
        delivery.ClientId = clientId;

        // Coordinates are authoritative; a moved point must not keep its stale cached address.
        delivery.PickupLocation = Moved(delivery.PickupLocation, merged.Pickup.Value!);
        delivery.DropoffLocation = Moved(delivery.DropoffLocation, merged.Dropoff.Value!);

        delivery.PackageDetails = merged.PackageDetails.Value!.Trim();
        delivery.PackageWeightKg = merged.PackageWeightKg.Value;
        delivery.DeliveryNotes = Blank(merged.DeliveryNotes.Value);
        delivery.WindowEarliestAt = Utc(merged.WindowEarliestAt.Value);
        delivery.WindowLatestAt = Utc(merged.WindowLatestAt.Value);

        var parties = await PartiesAsync(unitOfWork, [delivery], cancellationToken);

        await unitOfWork.CommitAsync(cancellationToken);

        sideEffects.ResolveAddresses(delivery.Id);

        return Summary(delivery, parties);
    }

    public async Task DeleteAsync(int id, CancellationToken cancellationToken)
    {
        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        // Loaded without its timeline: EF's client cascade would DELETE at trigger depth 1, where the
        // append-only guard raises; the database cascade runs at depth 2, which the guard permits.
        var delivery = await unitOfWork.Deliveries.GetByIdAsync(id, cancellationToken);

        accessGuard.RequireRole(UserRole.Admin);

        if (delivery is null)
        {
            throw NotFoundException.For("delivery", id);
        }

        unitOfWork.Deliveries.Remove(delivery);

        await unitOfWork.CommitAsync(cancellationToken);
    }

    public async Task<TimelineEntryView> ChangeStatusAsync(
        int id,
        ChangeDeliveryStatusCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var delivery = await unitOfWork.Deliveries.GetByIdAsync(id, cancellationToken);

        // Runs on a null row deliberately, so a driver is refused before learning whether the delivery exists.
        accessGuard.RequireAssignedDriver(delivery?.DriverId);

        if (delivery is null)
        {
            throw NotFoundException.For("delivery", id);
        }

        await statusValidator.EnsureValidAsync(command, cancellationToken);

        var previous = delivery.Status;

        var requested = command.Status!.Value;

        // Proof-required gate. No role test, deliberately: dispatch closes through the same path and uses the
        // note arm. The lifecycle is checked first so an illegal move gets the lifecycle's refusal, not
        // "capture a proof".
        if (requested == DeliveryStatus.Delivered
            && Delivery.NextStatuses(previous).Contains(requested)
            && Blank(command.Note) is null
            && !await unitOfWork.ProofOfDeliveries.ExistsForDeliveryAsync(id, cancellationToken))
        {
            throw new DomainRuleException(
                ErrorCode.DELIVERY_PROOF_REQUIRED,
                "A delivery is marked Delivered only once a proof of delivery has been captured, or "
                    + "with a note explaining why there is none.");
        }

        if (!delivery.TryChangeStatus(requested))
        {
            throw new DomainRuleException(
                ErrorCode.DELIVERY_INVALID_STATUS_TRANSITION,
                "A delivery in status " + previous + " cannot move to " + requested + ".");
        }

        var entry = new TimelineEntry(
            delivery.Id,
            currentUser.UserId,
            await ActorNameAsync(unitOfWork, cancellationToken),
            currentUser.Role,
            previous,
            requested,

            Blank(command.Note),
            timeProvider.GetUtcNow());

        // Staged, not saved: the status change and its entry commit together.
        unitOfWork.TimelineEntries.Add(entry);

        await unitOfWork.CommitAsync(cancellationToken);

        // After the commit: a failed send is recorded and must never roll back the status change.
        sideEffects.NotifyStatusChanged(delivery.Id, previous, requested);

        return View(entry);
    }

    public async Task<TimelineEntryView> AddNoteAsync(
        int id,
        AddDeliveryNoteCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var scope = accessGuard.RequireScope();

        await noteValidator.EnsureValidAsync(command, cancellationToken);

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        if (await unitOfWork.Deliveries.FindVisibleAsync(id, scope, cancellationToken) is null)
        {
            throw NotFoundException.For("delivery", id);
        }

        var entry = new TimelineEntry(
            id,
            currentUser.UserId,
            await ActorNameAsync(unitOfWork, cancellationToken),
            currentUser.Role,

            previousStatus: null,
            newStatus: null,
            command.Note!.Trim(),
            timeProvider.GetUtcNow());

        unitOfWork.TimelineEntries.Add(entry);

        await unitOfWork.CommitAsync(cancellationToken);

        return View(entry);
    }

    public async Task<IReadOnlyList<TimelineEntryView>> ListTimelineAsync(
        int id,
        CancellationToken cancellationToken)
    {
        var scope = accessGuard.RequireScope();

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        if (await unitOfWork.Deliveries.FindVisibleAsync(id, scope, cancellationToken) is null)
        {
            throw NotFoundException.For("delivery", id);
        }

        var entries = await unitOfWork.TimelineEntries.ListForDeliveryAsync(id, cancellationToken);

        return [.. entries.Select(View)];
    }

    public async Task<IReadOnlyList<PlaceMatch>> SearchPlacesAsync(
        SearchPlacesQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        // Guard before validator, so a driver is refused for being a driver. Same member as RequestAsync:
        // whoever may compose a delivery may search addresses.
        _ = accessGuard.RequireDeliveryComposer();

        await searchValidator.EnsureValidAsync(query, cancellationToken);

        var places = await geocoder.SearchAsync(query.Query!.Trim(), cancellationToken);

        return [.. places.Select(place =>
            new PlaceMatch(place.Address, new MapLocation(place.Latitude, place.Longitude)))];
    }

    // Creation days are local days; the upper bound is exclusive (midnight starting the next day).
    private DeliveryListCriteria Criteria(ListDeliveriesQuery query) =>
        new(
            query.Offset,
            query.Limit,
            ListSort.Parse<DeliverySort>(query.Sort),
            query.Descending,
            Blank(query.Driver),
            Blank(query.Client),
            Blank(query.Pickup),
            Blank(query.Dropoff),
            Blank(query.PackageDetails),
            Blank(query.DeliveryNotes),
            query.Status,
            query.CreatedFrom is { } from ? StartOfLocalDay(from) : null,

            // The last day there is has no day after it, and its end bounds nothing.
            query.CreatedTo is { } to && to != DateOnly.MaxValue ? StartOfLocalDay(to.AddDays(1)) : null,
            query.OverdueOnly ? timeProvider.GetUtcNow() : null);

    // Null when the instant is outside DateTimeOffset's range (first or last calendar day): no bound, not a 500.
    private DateTimeOffset? StartOfLocalDay(DateOnly day)
    {
        var zone = timeProvider.LocalTimeZone;
        var midnight = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);

        // A zone that springs forward at midnight has no 00:00 on that day; the day then starts at
        // the first instant it does have.
        while (zone.IsInvalidTime(midnight))
        {
            midnight = midnight.AddMinutes(15);
        }

        var offset = zone.GetUtcOffset(midnight);
        var utcTicks = midnight.Ticks - offset.Ticks;

        if (utcTicks < DateTimeOffset.MinValue.UtcTicks || utcTicks > DateTimeOffset.MaxValue.UtcTicks)
        {
            return null;
        }

        return new DateTimeOffset(midnight, offset).ToUniversalTime();
    }

    private static DeliveryParty? Party(int? id, string? name) =>
        id is { } value ? new DeliveryParty(value, name ?? string.Empty) : null;

    // A token outlives a deleted account; refuse with AUTH_UNAUTHENTICATED instead of hitting an FK violation.
    private async Task<string> ActorNameAsync(
        IUnitOfWork unitOfWork,
        CancellationToken cancellationToken)
    {
        var account = await unitOfWork.Users.GetByIdAsync(currentUser.UserId, cancellationToken)
            ?? throw new ForbiddenException(
                ErrorCode.AUTH_UNAUTHENTICATED,
                "The account behind these credentials no longer exists, so the actor of a timeline "
                    + "entry cannot be recorded.");

        var name = account.DisplayName;

        // Truncated to fit the column: two maximum-length names exceed it, and a 22001 at commit would be a 500.
        return name.Length <= TimelineEntry.ActorDisplayNameMaximumLength
            ? name
            : name[..TimelineEntry.ActorDisplayNameMaximumLength];
    }

    // The disclosure decision: dispatch sees who acted, drivers and clients see only the role.
    private TimelineEntryView View(TimelineEntry entry) =>
        new(
            entry.Id,
            currentUser.Role is UserRole.Admin or UserRole.Dispatcher
                ? entry.ActorDisplayName
                : null,
            entry.ActorRole,
            entry.PreviousStatus,
            entry.NewStatus,
            entry.Note,
            entry.OccurredAt);

    private static async Task<DriverId?> ResolveDriverAsync(
        IUnitOfWork unitOfWork,
        int? driverId,
        CancellationToken cancellationToken)
    {
        if (driverId is not { } id)
        {
            return null;
        }

        var driver = await unitOfWork.Drivers.GetByIdAsync(new DriverId(id), cancellationToken)
            ?? throw NotFoundException.For(ErrorCode.DELIVERY_DRIVER_NOT_FOUND, "driver", id);

        return driver.Id;
    }

    private static async Task<ClientId?> ResolveClientAsync(
        IUnitOfWork unitOfWork,
        int? clientId,
        CancellationToken cancellationToken)
    {
        if (clientId is not { } id)
        {
            return null;
        }

        var client = await unitOfWork.Clients.GetByIdAsync(new ClientId(id), cancellationToken)
            ?? throw NotFoundException.For(ErrorCode.DELIVERY_CLIENT_NOT_FOUND, "client", id);

        return client.Id;
    }

    private static Location Point(LocationInput input) =>
        new(input.Latitude!.Value, input.Longitude!.Value, Address: null, AddressResolvedAt: null);

    // Keeps the address only when the coordinates did not change, so a weight edit keeps a resolved address.
    private static Location Moved(Location current, LocationInput input) =>
        current.Latitude == input.Latitude && current.Longitude == input.Longitude
            ? current
            : Point(input);

    // Npgsql writes timestamptz only from offset zero; an unnormalized bound would throw at commit.
    private static DateTimeOffset? Utc(DateTimeOffset? value) => value?.ToUniversalTime();

    private static string? Blank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static LocationView View(Location location) =>
        new(new MapLocation(location.Latitude, location.Longitude), location.Address);

    private DeliverySummary Summary(Delivery delivery, DeliveryParties parties) =>
        Summary(delivery, parties.Driver(delivery.DriverId), parties.Client(delivery.ClientId));

    private DeliverySummary Summary(Delivery delivery, DeliveryParty? driver, DeliveryParty? client) =>
        new(
            delivery.Id,
            driver,
            client,
            View(delivery.PickupLocation),
            View(delivery.DropoffLocation),
            delivery.PackageDetails,
            delivery.PackageWeightKg,
            delivery.DeliveryNotes,
            delivery.WindowEarliestAt,
            delivery.WindowLatestAt,
            delivery.Status,
            delivery.CreatedAt,
            OverdueRule.IsOverdue(delivery, timeProvider.GetUtcNow()));

    private AssignedDeliverySummary Assigned(Delivery delivery) =>
        new(
            delivery.Id,
            View(delivery.PickupLocation),
            View(delivery.DropoffLocation),
            delivery.PackageDetails,
            delivery.PackageWeightKg,
            delivery.DeliveryNotes,
            delivery.WindowEarliestAt,
            delivery.WindowLatestAt,
            delivery.Status,
            delivery.CreatedAt,
            OverdueRule.IsOverdue(delivery, timeProvider.GetUtcNow()));

    // Delivery has no navigations to Driver or Client, and names live on Identity accounts, so parties are
    // resolved here with keyed reads of only the accounts the page names.
    private static async Task<DeliveryParties> PartiesAsync(
        IUnitOfWork unitOfWork,
        IReadOnlyCollection<Delivery> deliveries,
        CancellationToken cancellationToken)
    {
        var drivers = new Dictionary<DriverId, string>();
        var clients = new Dictionary<ClientId, string>();

        DriverId[] driverIds =
        [
            .. deliveries
                .Select(delivery => delivery.DriverId)
                .OfType<DriverId>()
                .Distinct(),
        ];

        if (driverIds.Length > 0)
        {
            foreach (var account in await unitOfWork.Users.ListByDriverIdsAsync(
                         driverIds,
                         cancellationToken))
            {
                if (account.DriverId is { } driverId)
                {
                    drivers[driverId] = account.DisplayName;
                }
            }
        }

        ClientId[] clientIds =
        [
            .. deliveries
                .Select(delivery => delivery.ClientId)
                .OfType<ClientId>()
                .Distinct(),
        ];

        if (clientIds.Length > 0)
        {
            foreach (var account in await unitOfWork.Users.ListByClientIdsAsync(
                         clientIds,
                         cancellationToken))
            {
                if (account.ClientId is { } clientId)
                {
                    clients[clientId] = account.DisplayName;
                }
            }
        }

        return new DeliveryParties(drivers, clients);
    }

    private sealed class DeliveryParties(
        IReadOnlyDictionary<DriverId, string> drivers,
        IReadOnlyDictionary<ClientId, string> clients)
    {
        // An empty name rather than null: null must keep meaning unassigned.
        public DeliveryParty? Driver(DriverId? driverId) =>
            driverId is { } id
                ? new DeliveryParty(
                    id.Value,
                    drivers.TryGetValue(id, out var name) ? name : string.Empty)
                : null;

        public DeliveryParty? Client(ClientId? clientId) =>
            clientId is { } id
                ? new DeliveryParty(
                    id.Value,
                    clients.TryGetValue(id, out var name) ? name : string.Empty)
                : null;
    }
}
