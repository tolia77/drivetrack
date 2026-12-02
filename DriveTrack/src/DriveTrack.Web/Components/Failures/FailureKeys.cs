using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;

namespace DriveTrack.Web.Components.Failures;

internal static class FailureKeys
{
    // Distinct is on the (field, key) pair, and each field is cut to its root segment: a form has a
    // Pickup input, not Pickup.Latitude.
    public static IReadOnlyList<ScreenFailure> For(DriveTrackException failure)
    {
        ArgumentNullException.ThrowIfNull(failure);

        if (failure is ValidationException validation && validation.FieldErrors.Count > 0)
        {
            return validation.FieldErrors
                .Select(field => new ScreenFailure(RootOf(field.Field), field.MessageKey))
                .Distinct()
                .ToArray();
        }

        return [new ScreenFailure(FieldOf(failure.Code), failure.Code.ToString())];
    }

    // Codes the service raises with no field but that a form shows beside one input. Not-found, forbidden
    // and transition codes are absent on purpose: they are about the record, not an input.
    private static readonly IReadOnlyDictionary<ErrorCode, string> FieldByCode =
        new Dictionary<ErrorCode, string>
        {
            [ErrorCode.DELIVERY_EXCEEDS_VEHICLE_CAPACITY] = "PackageWeightKg",
            [ErrorCode.AUTH_EMAIL_ALREADY_IN_USE] = "Email",
            [ErrorCode.AUTH_CURRENT_PASSWORD_INCORRECT] = "CurrentPassword",
            [ErrorCode.FLEET_LICENSE_PLATE_IN_USE] = "LicensePlate",
            [ErrorCode.FLEET_LICENSE_NUMBER_IN_USE] = "LicenseNumber",
        };

    public static string? FieldOf(ErrorCode code) => FieldByCode.GetValueOrDefault(code);

    public static IReadOnlyList<ScreenFailure> ClaimedBy(
        IReadOnlyList<ScreenFailure>? failures,
        string? field)
    {
        if (failures is null || failures.Count == 0 || string.IsNullOrWhiteSpace(field))
        {
            return [];
        }

        var wanted = field.Trim();

        return [.. failures.Where(failure =>
            string.Equals(failure.Field, wanted, StringComparison.Ordinal))];
    }

    // Subtracts what the screen claims rather than filtering what fields might claim, so a failure on an
    // input the screen does not render still reaches the banner.
    public static IReadOnlyList<ScreenFailure> Unclaimed(
        IReadOnlyList<ScreenFailure>? failures,
        string? fields)
    {
        if (failures is null || failures.Count == 0)
        {
            return [];
        }

        var claimed = Names(fields);

        return claimed.Count == 0
            ? failures
            : [.. failures.Where(failure =>
                failure.Field is not { } field || !claimed.Contains(field))];
    }

    // Public so the source scan pairing a banner with its DtFieldError controls parses the list the same way.
    public static IReadOnlySet<string> Names(string? fields) =>
        string.IsNullOrWhiteSpace(fields)
            ? new HashSet<string>(StringComparer.Ordinal)
            : fields
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToHashSet(StringComparer.Ordinal);

    private static string? RootOf(string field)
    {
        if (string.IsNullOrWhiteSpace(field))
        {
            return null;
        }

        var end = field.IndexOfAny(['.', '[']);
        var root = (end < 0 ? field : field[..end]).Trim();

        return root.Length == 0 ? null : root;
    }
}
