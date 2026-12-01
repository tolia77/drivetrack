using System.Globalization;

namespace DriveTrack.Domain.Drivers;

public readonly record struct DriverId(int Value)
{
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}
