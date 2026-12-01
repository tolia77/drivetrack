namespace DriveTrack.Application.Common.Errors;

public sealed class DomainRuleException : DriveTrackException
{
    public DomainRuleException(ErrorCode code, string message)
        : base(code, message)
    {
    }

    public DomainRuleException(ErrorCode code, string message, Exception? innerException)
        : base(code, message, innerException)
    {
    }
}
