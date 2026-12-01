using System.Collections.ObjectModel;

namespace DriveTrack.Application.Common.Errors;

public sealed class ValidationException : DriveTrackException
{
    public ValidationException(ErrorCode code, string message, IEnumerable<FieldError> fieldErrors)
        : base(code, message) => FieldErrors = Freeze(fieldErrors);

    public ValidationException(
        ErrorCode code,
        string message,
        IEnumerable<FieldError> fieldErrors,
        Exception? innerException)
        : base(code, message, innerException) => FieldErrors = Freeze(fieldErrors);

    public IReadOnlyList<FieldError> FieldErrors { get; }

    private static ReadOnlyCollection<FieldError> Freeze(IEnumerable<FieldError> fieldErrors)
    {
        ArgumentNullException.ThrowIfNull(fieldErrors);

        return new ReadOnlyCollection<FieldError>([.. fieldErrors]);
    }
}
