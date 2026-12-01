namespace DriveTrack.Application.Common.Errors;

// Message is for logs only; the wire message is always the localized resource for Code.
public abstract class DriveTrackException : Exception
{
    protected DriveTrackException(ErrorCode code, string message)
        : base(message) => Code = code;

    protected DriveTrackException(ErrorCode code, string message, Exception? innerException)
        : base(message, innerException) => Code = code;

    public ErrorCode Code { get; }
}
