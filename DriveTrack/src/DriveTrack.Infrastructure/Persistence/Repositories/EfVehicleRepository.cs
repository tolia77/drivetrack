using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Application.Vehicles;
using DriveTrack.Domain.Drivers;
using DriveTrack.Domain.Vehicles;
using Microsoft.EntityFrameworkCore;

namespace DriveTrack.Infrastructure.Persistence.Repositories;

internal sealed class EfVehicleRepository(AppDbContext context) : IVehicleRepository
{
    public Task<Vehicle?> GetByIdAsync(int id, CancellationToken cancellationToken) =>
        context.Vehicles.FirstOrDefaultAsync(vehicle => vehicle.Id == id, cancellationToken);

    public Task<Paged<Vehicle>> ListAsync(
        ListVehiclesQuery query,
        VehicleSort? sort,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var rows = context.Vehicles.AsNoTracking();

        if (ListQueries.Term(query.Search) is { } term)
        {
            var pattern = ListQueries.Contains(term);

            rows = rows.Where(vehicle =>
                EF.Functions.ILike(vehicle.Model, pattern, ListQueries.EscapeCharacter)
                || EF.Functions.ILike(vehicle.LicensePlate, pattern, ListQueries.EscapeCharacter));
        }

        var descending = query.Descending;

        // Every order ends on the id so pages never repeat or skip rows. Default is oldest first.
        return rows.ToPageAsync(
            filtered => sort switch
            {
                VehicleSort.Model => filtered.SortBy(vehicle => vehicle.Model, descending)
                    .ThenSortBy(vehicle => vehicle.Id, descending),
                VehicleSort.LicensePlate => filtered.SortBy(vehicle => vehicle.LicensePlate, descending)
                    .ThenSortBy(vehicle => vehicle.Id, descending),
                VehicleSort.CapacityKg => filtered.SortBy(vehicle => vehicle.CapacityKg, descending)
                    .ThenSortBy(vehicle => vehicle.Id, descending),
                _ => filtered.SortBy(vehicle => vehicle.Id, descending),
            },
            query.Offset,
            query.Limit,
            cancellationToken);
    }

    public async Task<IReadOnlyList<Vehicle>> ListAllAsync(CancellationToken cancellationToken) =>
        await context.Vehicles
            .AsNoTracking()
            .OrderBy(vehicle => vehicle.Id)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Vehicle>> ListUnassignedAsync(CancellationToken cancellationToken)
    {
        var held = context.Drivers
            .Where(driver => driver.VehicleId != null)
            .Select(driver => driver.VehicleId!.Value);

        return await context.Vehicles
            .AsNoTracking()
            .Where(vehicle => !held.Contains(vehicle.Id))
            .OrderBy(vehicle => vehicle.Id)
            .ToListAsync(cancellationToken);
    }

    public Task<Vehicle?> FindByLicensePlateAsync(
        string licensePlate,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(licensePlate);

        // Plain equality: plates are normalized on write, so the unique index serves this lookup.
        // ToUpper() here would defeat the index and compare .NET and PostgreSQL case rules.
        return context.Vehicles.FirstOrDefaultAsync(
            vehicle => vehicle.LicensePlate == licensePlate,
            cancellationToken);
    }

    public async Task<DriverId?> FindHolderAsync(int vehicleId, CancellationToken cancellationToken)
    {
        // Projected so a second tracked copy of a driver the caller may be editing is never loaded.
        var holders = await context.Drivers
            .AsNoTracking()
            .Where(driver => driver.VehicleId == vehicleId)
            .Select(driver => driver.Id)
            .Take(1)
            .ToListAsync(cancellationToken);

        return holders.Count == 0 ? null : holders[0];
    }

    public async Task<IReadOnlyList<Vehicle>> ListByNextMaintenanceAsync(
        int limit,
        CancellationToken cancellationToken) =>
        // Undated vehicles last, stated explicitly rather than relying on the provider's NULLS default.
        await context.Vehicles
            .AsNoTracking()
            .OrderBy(vehicle => vehicle.NextMaintenanceDate == null)
            .ThenBy(vehicle => vehicle.NextMaintenanceDate)
            .ThenBy(vehicle => vehicle.Id)
            .Take(limit)
            .ToListAsync(cancellationToken);

    public void Add(Vehicle vehicle) => context.Vehicles.Add(vehicle);

    public void Remove(Vehicle vehicle) => context.Vehicles.Remove(vehicle);
}
