using System.Globalization;

namespace DriveTrack.Application.Common.Errors;

public sealed class NotFoundException : DriveTrackException
{
    public NotFoundException(ErrorCode code, string message)
        : base(code, message)
    {
    }

    public NotFoundException(ErrorCode code, string message, Exception? innerException)
        : base(code, message, innerException)
    {
    }

    public static NotFoundException For(string resource, int id) =>
        For(ErrorCode.COMMON_NOT_FOUND, resource, id);

    public static NotFoundException For(ErrorCode code, string resource, int id) =>
        new(code, "No " + resource + " exists with id " + id.ToString(CultureInfo.InvariantCulture) + ".");
}
