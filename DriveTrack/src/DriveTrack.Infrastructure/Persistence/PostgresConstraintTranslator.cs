using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace DriveTrack.Infrastructure.Persistence;

/// <summary>The only code that knows SQLSTATEs; <c>ConstraintTranslationTests</c> keeps <c>PostgresException</c> out of the rest of src/.</summary>
internal static class PostgresConstraintTranslator
{
    private const string UniqueViolation = "23505";

    private const string CheckViolation = "23514";

    /// <summary>Gets the capability's own code, so a lost capture race answers the same as the service's pre-check.</summary>
    private const string ProofOfDeliveryPerDelivery = "ix_proof_of_deliveries_delivery_id";

    private const string DriverLicenseNumber = "ix_drivers_license_number";

    private const string VehicleLicensePlate = "ix_vehicles_license_plate";

    /// <summary>Anything but 23505/23514 (e.g. FK 23503) is returned unchanged: a defect, not a caller error.</summary>
    public static Exception Translate(DbUpdateException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        var postgres = FindPostgresException(exception);

        if (postgres is null)
        {
            return exception;
        }

        // The constraint name goes only into the exception message (the log), never onto the wire.
        var constraint = postgres.ConstraintName ?? "(unnamed)";

        return postgres.SqlState switch
        {
            UniqueViolation => new ConflictException(
                UniqueViolationCode(constraint),
                "Unique constraint '" + constraint + "' rejected the write (SQLSTATE 23505).",
                exception),

            CheckViolation => new ValidationException(
                ErrorCode.PERSISTENCE_CHECK_VIOLATION,
                "Check constraint '" + constraint + "' rejected the write (SQLSTATE 23514).",
                [],
                exception),

            _ => exception,
        };
    }

    private static ErrorCode UniqueViolationCode(string constraint) => constraint switch
    {
        ProofOfDeliveryPerDelivery => ErrorCode.DELIVERY_PROOF_ALREADY_CAPTURED,
        DriverLicenseNumber => ErrorCode.FLEET_LICENSE_NUMBER_IN_USE,
        VehicleLicensePlate => ErrorCode.FLEET_LICENSE_PLATE_IN_USE,
        _ => ErrorCode.PERSISTENCE_UNIQUE_VIOLATION,
    };

    /// <summary>EF, and a retrying execution strategy, may each wrap the PostgreSQL error.</summary>
    private static PostgresException? FindPostgresException(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException postgres)
            {
                return postgres;
            }
        }

        return null;
    }
}
