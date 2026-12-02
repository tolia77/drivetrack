using System.Globalization;
using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Application.Authorization;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Application.Reviews;
using DriveTrack.Application.Shifts;
using DriveTrack.Application.Vehicles;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Drivers;
using FluentValidation;

namespace DriveTrack.Application.Drivers;

// RequireRole(Dispatcher) also admits admins: the guard's admin override passes every check.
public sealed class DriverService(
    IUnitOfWorkFactory unitOfWorkFactory,
    IAccessGuard accessGuard,
    IReviewService reviews,
    IShiftService shifts,
    IValidator<CreateDriverCommand> createValidator,
    IValidator<UpdateDriverCommand> updateValidator,
    IValidator<ListDriversQuery> listValidator) : IDriverService
{
    public async Task<Paged<DriverSummary>> ListAsync(
        ListDriversQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        accessGuard.RequireRole(UserRole.Dispatcher);

        await listValidator.EnsureValidAsync(query, cancellationToken);

        Paged<DriverRow> page;

        // Closed before the rating and duty reads, which open scopes of their own.
        await using (var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken))
        {
            page = await unitOfWork.Drivers.ListPageAsync(
                query,
                ListSort.Parse<DriverSort>(query.Sort),
                cancellationToken);
        }

        var ratings = await RatingsAsync([.. page.Items.Select(row => row.Driver.Id)], cancellationToken);
        var onDuty = await OnDutyAsync(cancellationToken);

        return page.Map(row => Summary(
            row.Driver,
            new UserAccount(
                row.Driver.UserId,
                row.FirstName,
                row.LastName,
                row.Email,
                UserRole.Driver,
                row.Driver.Id,
                ClientId: null),
            Rating(ratings, row.Driver.Id),
            onDuty.Contains(row.Driver.Id)));
    }

    public async Task<IReadOnlyList<DriverSummary>> ListAllAsync(CancellationToken cancellationToken)
    {
        accessGuard.RequireRole(UserRole.Dispatcher);

        List<(Driver Driver, UserAccount Account)> rows;

        // Closed before the rating and duty reads, which open scopes of their own.
        await using (var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken))
        {
            var drivers = await unitOfWork.Drivers.ListAsync(cancellationToken);

            var accounts = (await unitOfWork.Users.ListByDriverIdsAsync(
                    [.. drivers.Select(driver => driver.Id)],
                    cancellationToken))
                .ToDictionary(account => account.DriverId!.Value);

            rows =
            [
                .. drivers.Select(driver => (
                    driver,
                    accounts.TryGetValue(driver.Id, out var account) ? account : throw Orphaned(driver))),
            ];
        }

        var ratings = await RatingsAsync([.. rows.Select(row => row.Driver.Id)], cancellationToken);

        var onDuty = await OnDutyAsync(cancellationToken);

        return
        [
            .. rows.Select(row => Summary(
                row.Driver,
                row.Account,
                Rating(ratings, row.Driver.Id),
                onDuty.Contains(row.Driver.Id))),
        ];
    }

    public async Task<DriverSummary> GetAsync(DriverId id, CancellationToken cancellationToken)
    {
        Driver driver;
        UserAccount account;

        await using (var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken))
        {
            var found = await unitOfWork.Drivers.GetByIdAsync(id, cancellationToken);

            accessGuard.RequireRole(UserRole.Dispatcher);

            driver = found ?? throw NotFoundException.For("driver", id.Value);
            account = await AccountAsync(unitOfWork, driver, cancellationToken);
        }

        var ratings = await RatingsAsync([driver.Id], cancellationToken);
        var onDuty = await OnDutyAsync(cancellationToken);

        return Summary(driver, account, Rating(ratings, driver.Id), onDuty.Contains(driver.Id));
    }

    public async Task<DriverSummary> CreateAsync(
        CreateDriverCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        accessGuard.RequireRole(UserRole.Dispatcher);

        await createValidator.EnsureValidAsync(command, cancellationToken);

        var email = command.Email!.Trim();
        var licenseNumber = NormalizeLicenseNumber(command.LicenseNumber!);

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        // The friendly check; the unique user-name index is the race backstop (also a 409).
        if (await unitOfWork.Users.EmailExistsAsync(email, cancellationToken))
        {
            throw new ConflictException(
                ErrorCode.AUTH_EMAIL_ALREADY_IN_USE,
                "An account already exists for the submitted email address.");
        }

        // Before the account is created, so a taken number is reported as such even when the account itself
        // would be refused (a weak password, say). The unique index alone would never be reached in that case.
        await RefuseDuplicateLicenseNumberAsync(unitOfWork, licenseNumber, keeping: null, cancellationToken);

        var account = await unitOfWork.Users.CreateAsync(
            new NewUserAccount(command.FirstName!.Trim(), command.LastName!.Trim(), email),
            command.Password!,
            UserRole.Driver,
            cancellationToken);

        var driver = new Driver
        {
            UserId = account.Id,
            LicenseNumber = licenseNumber,
        };

        unitOfWork.Drivers.Add(driver);

        // Inside this scope, so a refused assignment rolls back the account created above.
        await VehicleAssignment.ApplyAsync(unitOfWork, driver, command.VehicleId, cancellationToken);

        await unitOfWork.CommitAsync(cancellationToken);

        return Summary(driver, account, rating: null, onDuty: false);
    }

    public async Task<DriverSummary> UpdateAsync(
        DriverId id,
        UpdateDriverCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        Driver driver;
        UserAccount written;

        await using (var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken))
        {
            var found = await unitOfWork.Drivers.GetByIdAsync(id, cancellationToken);

            accessGuard.RequireRole(UserRole.Dispatcher);

            driver = found ?? throw NotFoundException.For("driver", id.Value);

            var account = await unitOfWork.Users.GetByIdAsync(driver.UserId, cancellationToken)
                ?? throw Orphaned(driver);

            var merged = command.MergedOnto(driver, account);

            await updateValidator.EnsureValidAsync(merged, cancellationToken);

            var firstName = merged.FirstName.Value!.Trim();
            var lastName = merged.LastName.Value!.Trim();

            if (!string.Equals(firstName, account.FirstName, StringComparison.Ordinal)
                || !string.Equals(lastName, account.LastName, StringComparison.Ordinal))
            {
                await unitOfWork.Users.UpdateNameAsync(driver.UserId, firstName, lastName, cancellationToken);
            }

            var licenseNumber = NormalizeLicenseNumber(merged.LicenseNumber.Value!);

            await RefuseDuplicateLicenseNumberAsync(unitOfWork, licenseNumber, keeping: driver.Id, cancellationToken);

            driver.LicenseNumber = licenseNumber;

            // Only on a real change: re-applying re-runs the capacity check and could block a plain rename
            // of a driver already over capacity.
            if (merged.VehicleId.Value != driver.VehicleId)
            {
                await VehicleAssignment.ApplyAsync(
                    unitOfWork,
                    driver,
                    merged.VehicleId.Value,
                    cancellationToken);
            }

            await unitOfWork.CommitAsync(cancellationToken);

            written = account with { FirstName = firstName, LastName = lastName };
        }

        var ratings = await RatingsAsync([driver.Id], cancellationToken);

        var onDuty = await OnDutyAsync(cancellationToken);

        return Summary(driver, written, Rating(ratings, driver.Id), onDuty.Contains(driver.Id));
    }

    public async Task DeleteAsync(DriverId id, CancellationToken cancellationToken)
    {
        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var driver = await unitOfWork.Drivers.GetByIdAsync(id, cancellationToken);

        accessGuard.RequireRole(UserRole.Dispatcher);

        if (driver is null)
        {
            throw NotFoundException.For("driver", id.Value);
        }

        // Delete the account, not just the driver row; cascades remove the rest and leave deliveries unassigned.
        await unitOfWork.Users.DeleteAsync(driver.UserId, cancellationToken);

        await unitOfWork.CommitAsync(cancellationToken);
    }

    // Upper-cased on write so the case-sensitive unique index enforces case-insensitive uniqueness.
    private static string NormalizeLicenseNumber(string licenseNumber) =>
        licenseNumber.Trim().ToUpperInvariant();

    // The friendly check; the unique licence-number index is the race backstop, translated to the same 409.
    private static async Task RefuseDuplicateLicenseNumberAsync(
        IUnitOfWork unitOfWork,
        string licenseNumber,
        DriverId? keeping,
        CancellationToken cancellationToken)
    {
        var holder = await unitOfWork.Drivers.FindByLicenseNumberAsync(licenseNumber, cancellationToken);

        if (holder is null || holder.Id == keeping)
        {
            return;
        }

        throw new ConflictException(
            ErrorCode.FLEET_LICENSE_NUMBER_IN_USE,
            // The number itself stays out: the message is logged, and a licence number is personal data.
            "The submitted licence number is already held by driver "
                + holder.Id.Value.ToString(CultureInfo.InvariantCulture) + ".");
    }

    private static async Task<UserAccount> AccountAsync(
        IUnitOfWork unitOfWork,
        Driver driver,
        CancellationToken cancellationToken) =>
        await unitOfWork.Users.GetByIdAsync(driver.UserId, cancellationToken)
            ?? throw Orphaned(driver);

    private async Task<Dictionary<DriverId, DriverRating>> RatingsAsync(
        IReadOnlyCollection<DriverId> driverIds,
        CancellationToken cancellationToken) =>
        (await reviews.ListDriverRatingsAsync(driverIds, cancellationToken))
            .ToDictionary(rating => rating.DriverId);

    // Null, never zero: an unrated driver must not sort below every rated one.
    private static DriverRating? Rating(
        IReadOnlyDictionary<DriverId, DriverRating> ratings,
        DriverId driverId) =>
        ratings.TryGetValue(driverId, out var rating) ? rating : null;

    private async Task<HashSet<DriverId>> OnDutyAsync(CancellationToken cancellationToken) =>
        [.. await shifts.ListOnDutyDriverIdsAsync(cancellationToken)];

    private static InvalidOperationException Orphaned(Driver driver) =>
        new(
            "Driver " + driver.Id.Value.ToString(CultureInfo.InvariantCulture)
                + " references user "
                + driver.UserId.Value.ToString(CultureInfo.InvariantCulture)
                + ", which does not exist.");

    private static DriverSummary Summary(
        Driver driver,
        UserAccount account,
        DriverRating? rating,
        bool onDuty) =>
        new(
            driver.Id,
            account.Id,
            account.FirstName,
            account.LastName,
            account.Email,
            driver.LicenseNumber,
            driver.VehicleId,
            driver.Vehicle?.Model,
            driver.Vehicle?.LicensePlate,

            rating?.Average,
            rating?.ReviewCount ?? 0,

            onDuty);
}
