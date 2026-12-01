using System.Globalization;

namespace DriveTrack.Domain.Clients;

public readonly record struct ClientId(int Value)
{
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}
