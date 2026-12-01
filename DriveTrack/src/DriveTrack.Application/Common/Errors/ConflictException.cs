namespace DriveTrack.Application.Common.Errors;

public sealed class ConflictException : DriveTrackException
{
    public ConflictException(ErrorCode code, string message)
        : base(code, message)
    {
    }

    public ConflictException(ErrorCode code, string message, Exception? innerException)
        : base(code, message, innerException)
    {
    }
}
