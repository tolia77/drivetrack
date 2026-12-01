using System.Globalization;

namespace DriveTrack.Domain.Accounts;

/// <summary>Distinct from DriverId and ClientId so ownership checks cannot compare the wrong ids.</summary>
public readonly record struct UserId(int Value)
{
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}
