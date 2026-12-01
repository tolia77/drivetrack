namespace DriveTrack.Application.Common.Errors;

public sealed class ForbiddenException : DriveTrackException
{
    public ForbiddenException(ErrorCode code, string message)
        : base(code, message)
    {
    }

    public ForbiddenException(ErrorCode code, string message, Exception? innerException)
        : base(code, message, innerException)
    {
    }
}
