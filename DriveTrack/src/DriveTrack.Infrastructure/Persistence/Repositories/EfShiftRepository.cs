using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Application.Shifts;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Drivers;
using DriveTrack.Domain.Shifts;
using Microsoft.EntityFrameworkCore;

namespace DriveTrack.Infrastructure.Persistence.Repositories;

internal sealed class EfShiftRepository(AppDbContext context) : IShiftRepository
{
    public Task<Shift?> GetByIdAsync(int id, CancellationToken cancellationToken) =>
        context.Shifts.FirstOrDefaultAsync(shift => shift.Id == id, cancellationToken);

    public Task<Shift?> FindOpenAsync(DriverId driverId, CancellationToken cancellationToken) =>
        // Tracked: ending a shift writes to this row. EndedAt == null matches the index's filter.
        context.Shifts.FirstOrDefaultAsync(
            shift => shift.DriverId == driverId && shift.EndedAt == null,
            cancellationToken);

    public Task<bool> AnyOverlappingAsync(
        DriverId driverId,
        DateTimeOffset start,
        DateTimeOffset? end,
        int? excludingId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        // Offset zero, because Npgsql binds a timestamptz parameter at no other.
        var from = start.ToUniversalTime();
        var to = (end ?? now).ToUniversalTime();
        var present = now.ToUniversalTime();

        // Half-open windows overlap when each starts before the other ends; an open shift ends now.
        var shifts = context.Shifts
            .AsNoTracking()
            .Where(shift => shift.DriverId == driverId
                && shift.StartedAt < to
                && (shift.EndedAt ?? present) > from);

        if (excludingId is { } id)
        {
            shifts = shifts.Where(shift => shift.Id != id);
        }

        return shifts.AnyAsync(cancellationToken);
    }

    public async Task<Paged<ShiftRow>> ListAsync(
        DriverId? driverId,
        ListShiftsQuery query,
        ShiftSort? sort,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var shifts = context.Shifts.AsNoTracking();

        if (driverId is { } driver)
        {
            shifts = shifts.Where(shift => shift.DriverId == driver);
        }

        if (query.OpenOnly)
        {
            shifts = shifts.Where(shift => shift.EndedAt == null);
        }

        // Correlated subquery rather than a join, so a shift with a missing account keeps an empty name.
        // (int)(object) is the one translatable spelling of the integer behind a typed id.
        var rows = shifts.Select(shift => new Row
        {
            Shift = shift,
            DriverName = context.Drivers
                .Where(candidate => candidate.Id == shift.DriverId)
                .Join(
                    context.Users,
                    candidate => (int)(object)candidate.UserId,
                    user => user.Id,
                    (candidate, user) => user)
                .Select(AccountNames.Display)
                .FirstOrDefault(),
        });

        if (ListQueries.Term(query.Search) is { } term)
        {
            var pattern = ListQueries.Contains(term);

            rows = rows.Where(row => EF.Functions.ILike(row.DriverName!, pattern, ListQueries.EscapeCharacter));
        }

        var descending = query.Descending;

        // Every order ends on the id so pages never repeat or skip rows. Default is newest first.
        var page = await rows.ToPageAsync(
            filtered => sort switch
            {
                ShiftSort.Driver => filtered.SortBy(row => row.DriverName ?? string.Empty, descending)
                    .ThenSortBy(row => row.Shift.Id, descending),
                ShiftSort.StartedAt => filtered.SortBy(row => row.Shift.StartedAt, descending)
                    .ThenSortBy(row => row.Shift.Id, descending),

                ShiftSort.EndedAt => filtered.SortNullsLastBy(row => row.Shift.EndedAt, descending)
                    .ThenSortBy(row => row.Shift.Id, descending),
                _ => filtered.SortBy(row => row.Shift.StartedAt, !descending)
                    .ThenSortBy(row => row.Shift.Id, !descending),
            },
            query.Offset,
            query.Limit,
            cancellationToken);

        return page.Map(row => new ShiftRow(row.Shift, row.DriverName ?? string.Empty));
    }

    public async Task<IReadOnlyList<DriverId>> ListOpenDriverIdsAsync(
        CancellationToken cancellationToken) =>
        await context.Shifts
            .AsNoTracking()
            .Where(shift => shift.EndedAt == null)
            .Select(shift => shift.DriverId)
            .Distinct()
            .ToListAsync(cancellationToken);

    public Task<DateTimeOffset?> FindEarliestOpenStartAsync(CancellationToken cancellationToken) =>
        // Min over a nullable projection answers null for an empty set rather than throwing.
        context.Shifts
            .AsNoTracking()
            .Where(shift => shift.EndedAt == null)
            .Select(shift => (DateTimeOffset?)shift.StartedAt)
            .MinAsync(cancellationToken);

    public void Add(Shift shift) => context.Shifts.Add(shift);

    public void Remove(Shift shift) => context.Shifts.Remove(shift);

    // Populated by an object initializer so EF can translate queries over it.
    private sealed class Row
    {
        public Shift Shift { get; init; } = null!;

        public string? DriverName { get; init; }
    }
}
