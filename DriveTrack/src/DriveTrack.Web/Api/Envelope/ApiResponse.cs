using System.Text.Json.Serialization;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;

namespace DriveTrack.Web.Api.Envelope;

/// <summary>Message always comes from the resource catalogue, never from an exception.</summary>
public sealed record ApiError(
    ErrorCode Code,
    string Message,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyDictionary<string, string[]>? Fields);

/// <summary>Every REST response, success or failure, has this shape.</summary>
public sealed record ApiResponse(bool Success, object? Data, ApiError? Error)
{
    public static ApiResponse Ok(object? data) => new(true, data, null);

    public static ApiResponse Failure(
        ErrorCode code,
        string message,
        IReadOnlyDictionary<string, string[]>? fields = null) =>
        new(false, null, new ApiError(code, message, fields));
}
