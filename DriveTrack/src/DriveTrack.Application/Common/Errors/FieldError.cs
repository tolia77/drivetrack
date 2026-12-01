using System.Collections.ObjectModel;

namespace DriveTrack.Application.Common.Errors;

public sealed record FieldError(string Field, string MessageKey);
