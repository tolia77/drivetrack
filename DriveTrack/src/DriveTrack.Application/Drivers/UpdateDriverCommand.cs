using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Application.Common;
using DriveTrack.Domain.Drivers;

namespace DriveTrack.Application.Drivers;

// VehicleId: absent leaves the assignment alone, present-and-null releases it.
public sealed record UpdateDriverCommand(
    Optional<string> FirstName,
    Optional<string> LastName,
    Optional<string> LicenseNumber,
    Optional<int?> VehicleId)
{
    // The validator judges this merged state, so an update that only releases a vehicle is not refused
    // for the fields it omits.
    internal UpdateDriverCommand MergedOnto(Driver driver, UserAccount account)
    {
        ArgumentNullException.ThrowIfNull(driver);
        ArgumentNullException.ThrowIfNull(account);

        return new UpdateDriverCommand(
            Optional<string>.Present(FirstName.Or(account.FirstName)),
            Optional<string>.Present(LastName.Or(account.LastName)),
            Optional<string>.Present(LicenseNumber.Or(driver.LicenseNumber)),
            Optional<int?>.Present(VehicleId.Or(driver.VehicleId)));
    }
}
