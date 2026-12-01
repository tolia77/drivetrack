using System.Globalization;
using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Application.Authorization;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Drivers;
using DriveTrack.Domain.Shifts;
using FluentValidation;

namespace DriveTrack.Application.Shifts;

/// <summary>
/// Guard calls stay inline in each public method: <c>GuardCoverageTests</c> reads each method's own IL.
/// Never depend on <c>IDriverService</c> or <c>unitOfWork.Drivers</c>: DriverService injects this
/// service, so that would be a constructor cycle.
/// </summary>
public sealed class ShiftService(
    IUnitOfWorkFactory unitOfWorkFactory,
    IAccessGuard accessGuard,
    TimeProvider timeProvider,
    IValidator<CreateShiftCommand> createValidator,
    IValidator<ShiftState> stateValidator,
    IValidator<ListShiftsQuery> listValidator) : IShiftService
{
    public async Task<Paged<ShiftSummary>> ListAsync(
        ListShiftsQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        // The guard's narrowing overrides the query's DriverId, so a driver cannot widen their listing.
        var scope = accessGuard.RequireShiftScope();

        await listValidator.EnsureValidAsync(query, cancellationToken);

        var driverId = scope ?? (query.DriverId is { } filter ? new DriverId(filter) : null);

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var shifts = await unitOfWork.Shifts.ListAsync(
            driverId,
            query,
            ListSort.Parse<ShiftSort>(query.Sort),
            cancellationToken);

        return shifts.Map(row => Summary(row.Shift, row.DriverName));
    }

    public async Task<ShiftSummary> GetAsync(int id, CancellationToken cancellationToken)
    {
        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var shift = await unitOfWork.Shifts.GetByIdAsync(id, cancellationToken);

        // A missing shift reaches the guard as null, so an unauthorized caller never learns it exists.
        accessGuard.RequireShiftOwner(shift?.DriverId);

        if (shift is null)
        {
            throw NotFoundException.For("shift", id);
        }

        var names = await DriverNamesAsync(unitOfWork, [shift.DriverId], cancellationToken);

        return Summary(shift, Name(names, shift.DriverId));
    }

    public async Task<ShiftSummary> StartAsync(
        StartShiftCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        accessGuard.RequireShiftOwner(command.DriverId);

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var name = await RequireDriverNameAsync(unitOfWork, command.DriverId, cancellationToken);

        // Friendly pre-check; the partial unique index is the race backstop (also a 409).
        if (await unitOfWork.Shifts.FindOpenAsync(command.DriverId, cancellationToken) is not null)
        {
            throw AlreadyOpen(command.DriverId);
        }

        var startedAt = timeProvider.GetUtcNow();

        // An open shift only occupies time up to now, so a window rostered for later does not collide.
        if (await unitOfWork.Shifts.AnyOverlappingAsync(
                command.DriverId, startedAt, end: null, excludingId: null, startedAt, cancellationToken))
        {
            throw Overlapping(command.DriverId);
        }

        var shift = new Shift
        {
            DriverId = command.DriverId,

            // Injected clock, never DateTimeOffset.UtcNow: a caller must not be able to backdate going on duty.
            StartedAt = startedAt,
        };

        unitOfWork.Shifts.Add(shift);

        await unitOfWork.CommitAsync(cancellationToken);

        return Summary(shift, name);
    }

    public async Task<ShiftSummary> EndAsync(
        EndShiftCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        accessGuard.RequireShiftOwner(command.DriverId);

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var name = await RequireDriverNameAsync(unitOfWork, command.DriverId, cancellationToken);

        var shift = await unitOfWork.Shifts.FindOpenAsync(command.DriverId, cancellationToken)
            ?? throw new ConflictException(
                ErrorCode.SHIFT_NOT_OPEN,
                "Driver " + command.DriverId.Value.ToString(CultureInfo.InvariantCulture)
                    + " has no open shift, so there is nothing to end.");

        var endedAt = timeProvider.GetUtcNow();

        // Backstop for rows written before the future-start rule, or a clock that stepped backwards.
        await stateValidator.EnsureValidAsync(
            new ShiftState(shift.StartedAt, endedAt),
            cancellationToken);

        shift.EndedAt = endedAt;

        await unitOfWork.CommitAsync(cancellationToken);

        return Summary(shift, name);
    }

    public async Task<ShiftSummary> CreateAsync(
        CreateShiftCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        accessGuard.RequireShiftOwner(command.DriverId);

        await createValidator.EnsureValidAsync(command, cancellationToken);

        // Screens send local offsets; Npgsql writes timestamptz only at offset zero.
        var state = new ShiftState(command.StartedAt.ToUniversalTime(), command.EndedAt?.ToUniversalTime());

        RefuseOpenInFuture(state, timeProvider.GetUtcNow());

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var name = await RequireDriverNameAsync(unitOfWork, command.DriverId, cancellationToken);

        // Only when the new row would be open: the index only looks at open rows.
        if (command.EndedAt is null
            && await unitOfWork.Shifts.FindOpenAsync(command.DriverId, cancellationToken) is not null)
        {
            throw AlreadyOpen(command.DriverId);
        }

        // After the open-shift lookup, so a second open shift keeps its friendlier message.
        if (await unitOfWork.Shifts.AnyOverlappingAsync(
                command.DriverId,
                state.StartedAt,
                state.EndedAt,
                excludingId: null,
                timeProvider.GetUtcNow(),
                cancellationToken))
        {
            throw Overlapping(command.DriverId);
        }

        var shift = new Shift
        {
            DriverId = command.DriverId,
            StartedAt = state.StartedAt,
            EndedAt = state.EndedAt,
        };

        unitOfWork.Shifts.Add(shift);

        await unitOfWork.CommitAsync(cancellationToken);

        return Summary(shift, name);
    }

    public async Task<ShiftSummary> UpdateAsync(
        int id,
        UpdateShiftCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var shift = await unitOfWork.Shifts.GetByIdAsync(id, cancellationToken);

        accessGuard.RequireShiftOwner(shift?.DriverId);

        if (shift is null)
        {
            throw NotFoundException.For("shift", id);
        }

        var merged = command.MergedOnto(shift);

        await stateValidator.EnsureValidAsync(merged, cancellationToken);

        // Offset zero for Npgsql, as on the create path.
        merged = new ShiftState(merged.StartedAt.ToUniversalTime(), merged.EndedAt?.ToUniversalTime());

        RefuseOpenInFuture(merged, timeProvider.GetUtcNow());

        if (await unitOfWork.Shifts.AnyOverlappingAsync(
                shift.DriverId,
                merged.StartedAt,
                merged.EndedAt,
                shift.Id,
                timeProvider.GetUtcNow(),
                cancellationToken))
        {
            throw Overlapping(shift.DriverId);
        }

        shift.StartedAt = merged.StartedAt;

        shift.EndedAt = merged.EndedAt;

        var name = await RequireDriverNameAsync(unitOfWork, shift.DriverId, cancellationToken);

        await unitOfWork.CommitAsync(cancellationToken);

        return Summary(shift, name);
    }

    public async Task DeleteAsync(int id, CancellationToken cancellationToken)
    {
        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var shift = await unitOfWork.Shifts.GetByIdAsync(id, cancellationToken);

        accessGuard.RequireShiftOwner(shift?.DriverId);

        if (shift is null)
        {
            throw NotFoundException.For("shift", id);
        }

        unitOfWork.Shifts.Remove(shift);

        await unitOfWork.CommitAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<DriverId>> ListOnDutyDriverIdsAsync(
        CancellationToken cancellationToken)
    {
        // Guard first, so the decision does not depend on whether anyone is on duty.
        accessGuard.RequireRole(UserRole.Dispatcher);

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        return await unitOfWork.Shifts.ListOpenDriverIdsAsync(cancellationToken);
    }

    private static ConflictException AlreadyOpen(DriverId driverId) =>
        new(
            ErrorCode.SHIFT_ALREADY_OPEN,
            "Driver " + driverId.Value.ToString(CultureInfo.InvariantCulture)
                + " already has an open shift.");

    private static ConflictException Overlapping(DriverId driverId) =>
        new(
            ErrorCode.SHIFT_OVERLAPS_EXISTING,
            "Driver " + driverId.Value.ToString(CultureInfo.InvariantCulture)
                + " already has a shift overlapping that window.");

    // Needs the injected clock, so it cannot live in ShiftStateValidator.
    private static void RefuseOpenInFuture(ShiftState state, DateTimeOffset now)
    {
        if (state.EndedAt is null && state.StartedAt > now)
        {
            throw new Common.Errors.ValidationException(
                ErrorCode.COMMON_VALIDATION_FAILED,
                "An open shift may not start in the future.",
                [new FieldError(nameof(ShiftState.StartedAt), nameof(ErrorCode.SHIFT_OPEN_START_IN_FUTURE))]);
        }
    }

    private static async Task<Dictionary<DriverId, string>> DriverNamesAsync(
        IUnitOfWork unitOfWork,
        IReadOnlyCollection<DriverId> driverIds,
        CancellationToken cancellationToken)
    {
        var names = new Dictionary<DriverId, string>();

        foreach (var account in await unitOfWork.Users.ListByDriverIdsAsync(
                     driverIds,
                     cancellationToken))
        {
            if (account.DriverId is { } driverId)
            {
                names[driverId] = account.DisplayName;
            }
        }

        return names;
    }

    // Answers 404 rather than letting the FK violation (23503, deliberately untranslated) become a 500.
    private static async Task<string> RequireDriverNameAsync(
        IUnitOfWork unitOfWork,
        DriverId driverId,
        CancellationToken cancellationToken)
    {
        var names = await DriverNamesAsync(unitOfWork, [driverId], cancellationToken);

        return names.TryGetValue(driverId, out var name)
            ? name
            : throw NotFoundException.For("driver", driverId.Value);
    }

    private static string Name(IReadOnlyDictionary<DriverId, string> names, DriverId driverId) =>
        names.TryGetValue(driverId, out var name) ? name : string.Empty;

    private static ShiftSummary Summary(Shift shift, string driverName) =>
        new(
            shift.Id,
            shift.DriverId,
            driverName,
            shift.StartedAt,
            shift.EndedAt,
            shift.EndedAt is null);
}
