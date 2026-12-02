using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Application.Drivers;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Drivers;
using DriveTrack.Domain.Vehicles;
using Microsoft.EntityFrameworkCore;

namespace DriveTrack.Infrastructure.Persistence.Repositories;

internal sealed class EfDriverRepository(AppDbContext context) : IDriverRepository
{
    public Task<Driver?> GetByIdAsync(DriverId id, CancellationToken cancellationToken) =>
        context.Drivers
            .Include(driver => driver.Vehicle)
            .FirstOrDefaultAsync(driver => driver.Id == id, cancellationToken);

    public async Task<IReadOnlyList<Driver>> ListAsync(CancellationToken cancellationToken) =>
        await context.Drivers
            .AsNoTracking()
            .Include(driver => driver.Vehicle)
            .OrderBy(driver => driver.Id)
            .ToListAsync(cancellationToken);

    public async Task<Paged<DriverRow>> ListPageAsync(
        ListDriversQuery query,
        DriverSort? sort,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        // (int)(object) is the one translatable spelling of the integer behind a typed id.
        var rows = context.Drivers
            .AsNoTracking()
            .Join(
                context.Users,
                driver => (int)(object)driver.UserId,
                user => user.Id,
                (driver, user) => new Row
                {
                    Driver = driver,
                    Vehicle = driver.Vehicle,
                    FirstName = user.FirstName,
                    LastName = user.LastName,
                    Email = user.Email ?? string.Empty,
                });

        if (ListQueries.Term(query.Search) is { } term)
        {
            var pattern = ListQueries.Contains(term);

            rows = rows.Where(row =>
                EF.Functions.ILike(row.FirstName, pattern, ListQueries.EscapeCharacter)
                || EF.Functions.ILike(row.LastName, pattern, ListQueries.EscapeCharacter)
                || EF.Functions.ILike(row.Email, pattern, ListQueries.EscapeCharacter)
                || EF.Functions.ILike(row.Driver.LicenseNumber, pattern, ListQueries.EscapeCharacter)
                || (row.Vehicle != null
                    && (EF.Functions.ILike(row.Vehicle.Model, pattern, ListQueries.EscapeCharacter)
                        || EF.Functions.ILike(row.Vehicle.LicensePlate, pattern, ListQueries.EscapeCharacter))));
        }

        var descending = query.Descending;

        var page = await rows.ToPageAsync(
            filtered => sort switch
            {
                DriverSort.FirstName => filtered.SortBy(row => row.FirstName, descending)
                    .ThenSortBy(row => row.Driver.Id, descending),
                DriverSort.LastName => filtered.SortBy(row => row.LastName, descending)
                    .ThenSortBy(row => row.FirstName, descending)
                    .ThenSortBy(row => row.Driver.Id, descending),
                DriverSort.Email => filtered.SortBy(row => row.Email, descending)
                    .ThenSortBy(row => row.Driver.Id, descending),
                DriverSort.LicenseNumber => filtered.SortBy(row => row.Driver.LicenseNumber, descending)
                    .ThenSortBy(row => row.Driver.Id, descending),

                DriverSort.Vehicle => filtered
                    .SortNullsLastBy(row => row.Vehicle == null ? null : row.Vehicle.Model, descending)
                    .ThenSortBy(row => row.Driver.Id, descending),

                DriverSort.Rating => filtered
                    .SortNullsLastBy(
                        row => context.Reviews
                            .Join(
                                context.Deliveries,
                                review => review.DeliveryId,
                                delivery => delivery.Id,
                                (review, delivery) => new { delivery.DriverId, review.Rating })
                            .Where(rated => rated.DriverId == row.Driver.Id)
                            .Average(rated => (double?)rated.Rating),
                        descending)
                    .ThenSortBy(row => row.Driver.Id, descending),
                _ => filtered.SortBy(row => row.Driver.Id, descending),
            },
            query.Offset,
            query.Limit,
            cancellationToken);

        return page.Map(row =>
        {
            row.Driver.Vehicle = row.Vehicle;

            return new DriverRow(row.Driver, row.FirstName, row.LastName, row.Email);
        });
    }

    public Task<Driver?> FindByLicenseNumberAsync(
        string licenseNumber,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(licenseNumber);

        // Plain equality: numbers are normalized on write, so the unique index serves this lookup.
        // ToUpper() here would defeat the index and compare .NET and PostgreSQL case rules.
        // No tracking: the caller may already hold the driver it is editing.
        return context.Drivers
            .AsNoTracking()
            .FirstOrDefaultAsync(driver => driver.LicenseNumber == licenseNumber, cancellationToken);
    }

    public void Add(Driver driver) => context.Drivers.Add(driver);

    // Populated by an object initializer so EF can translate queries over it.
    private sealed class Row
    {
        public Driver Driver { get; init; } = null!;

        public Vehicle? Vehicle { get; init; }

        public string FirstName { get; init; } = string.Empty;

        public string LastName { get; init; } = string.Empty;

        public string Email { get; init; } = string.Empty;
    }
}
