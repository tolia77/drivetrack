using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using Microsoft.AspNetCore.Http;

namespace DriveTrack.Web.Api.Envelope;

/// <summary>The one status table; nothing maps a status inline.</summary>
internal static class ErrorContract
{
    // The default arm throws rather than returning 500 so ErrorContractTests catches unmapped codes.
    public static int StatusFor(ErrorCode code) => code switch
    {
        ErrorCode.COMMON_UNEXPECTED_ERROR => StatusCodes.Status500InternalServerError,
        ErrorCode.COMMON_NOT_FOUND => StatusCodes.Status404NotFound,
        ErrorCode.COMMON_VALIDATION_FAILED => StatusCodes.Status422UnprocessableEntity,
        ErrorCode.COMMON_CONFLICT => StatusCodes.Status409Conflict,

        ErrorCode.COMMON_FIELD_REQUIRED => StatusCodes.Status422UnprocessableEntity,
        ErrorCode.COMMON_PAGING_OFFSET_INVALID => StatusCodes.Status422UnprocessableEntity,
        ErrorCode.COMMON_PAGING_LIMIT_INVALID => StatusCodes.Status422UnprocessableEntity,
        ErrorCode.COMMON_SORT_INVALID => StatusCodes.Status422UnprocessableEntity,
        ErrorCode.COMMON_COORDINATE_OUT_OF_RANGE => StatusCodes.Status422UnprocessableEntity,
        ErrorCode.AUTH_UNAUTHENTICATED => StatusCodes.Status401Unauthorized,
        ErrorCode.AUTH_FORBIDDEN => StatusCodes.Status403Forbidden,

        // Status comes from the code, not the exception type: a ForbiddenException with this code is 401.
        ErrorCode.AUTH_INVALID_CREDENTIALS => StatusCodes.Status401Unauthorized,

        ErrorCode.AUTH_EMAIL_ALREADY_IN_USE => StatusCodes.Status409Conflict,

        ErrorCode.AUTH_EMAIL_INVALID => StatusCodes.Status422UnprocessableEntity,
        ErrorCode.AUTH_PHONE_NUMBER_INVALID => StatusCodes.Status422UnprocessableEntity,
        ErrorCode.AUTH_PASSWORD_TOO_WEAK => StatusCodes.Status422UnprocessableEntity,
        ErrorCode.AUTH_PASSWORD_CONFIRMATION_MISMATCH => StatusCodes.Status422UnprocessableEntity,

        // Not 401: that would read as an expired session and bounce the signed-in user to sign-in.
        ErrorCode.AUTH_CURRENT_PASSWORD_INCORRECT => StatusCodes.Status422UnprocessableEntity,

        ErrorCode.AUTH_FIRST_NAME_TOO_LONG => StatusCodes.Status422UnprocessableEntity,
        ErrorCode.AUTH_LAST_NAME_TOO_LONG => StatusCodes.Status422UnprocessableEntity,
        ErrorCode.AUTH_PASSWORD_TOO_LONG => StatusCodes.Status422UnprocessableEntity,

        ErrorCode.FLEET_VEHICLE_ALREADY_ASSIGNED => StatusCodes.Status409Conflict,
        ErrorCode.FLEET_VEHICLE_IN_USE => StatusCodes.Status409Conflict,
        ErrorCode.FLEET_LICENSE_PLATE_IN_USE => StatusCodes.Status409Conflict,
        ErrorCode.FLEET_LICENSE_NUMBER_IN_USE => StatusCodes.Status409Conflict,

        ErrorCode.FLEET_MODEL_TOO_LONG => StatusCodes.Status422UnprocessableEntity,
        ErrorCode.FLEET_LICENSE_PLATE_TOO_LONG => StatusCodes.Status422UnprocessableEntity,
        ErrorCode.FLEET_CAPACITY_NOT_POSITIVE => StatusCodes.Status422UnprocessableEntity,
        ErrorCode.FLEET_CAPACITY_TOO_LARGE => StatusCodes.Status422UnprocessableEntity,
        ErrorCode.FLEET_MILEAGE_NEGATIVE => StatusCodes.Status422UnprocessableEntity,
        ErrorCode.FLEET_LICENSE_NUMBER_TOO_LONG => StatusCodes.Status422UnprocessableEntity,

        // A named party is missing, distinct from the addressed resource being missing.
        ErrorCode.DELIVERY_DRIVER_NOT_FOUND => StatusCodes.Status404NotFound,
        ErrorCode.DELIVERY_CLIENT_NOT_FOUND => StatusCodes.Status404NotFound,

        ErrorCode.DELIVERY_EXCEEDS_VEHICLE_CAPACITY => StatusCodes.Status409Conflict,

        ErrorCode.DELIVERY_PACKAGE_DETAILS_TOO_LONG => StatusCodes.Status422UnprocessableEntity,
        ErrorCode.DELIVERY_NOTES_TOO_LONG => StatusCodes.Status422UnprocessableEntity,
        ErrorCode.DELIVERY_PACKAGE_WEIGHT_NOT_POSITIVE => StatusCodes.Status422UnprocessableEntity,
        ErrorCode.DELIVERY_PACKAGE_WEIGHT_TOO_LARGE => StatusCodes.Status422UnprocessableEntity,
        ErrorCode.DELIVERY_WINDOW_ENDS_BEFORE_IT_STARTS => StatusCodes.Status422UnprocessableEntity,
        ErrorCode.DELIVERY_NOTE_TOO_LONG => StatusCodes.Status422UnprocessableEntity,
        ErrorCode.DELIVERY_STATUS_UNKNOWN => StatusCodes.Status422UnprocessableEntity,
        ErrorCode.DELIVERY_RECIPIENT_NAME_TOO_LONG => StatusCodes.Status422UnprocessableEntity,
        ErrorCode.DELIVERY_PROOF_SIGNATURE_REQUIRED => StatusCodes.Status422UnprocessableEntity,
        ErrorCode.DELIVERY_PROOF_PHOTO_REQUIRED => StatusCodes.Status422UnprocessableEntity,
        ErrorCode.DELIVERY_PROOF_TOO_MANY_PHOTOS => StatusCodes.Status422UnprocessableEntity,
        ErrorCode.DELIVERY_PLACE_QUERY_TOO_SHORT => StatusCodes.Status422UnprocessableEntity,

        // 409, not 422: the request is well formed; the delivery's current state refuses it.
        ErrorCode.DELIVERY_INVALID_STATUS_TRANSITION => StatusCodes.Status409Conflict,

        ErrorCode.DELIVERY_PROOF_REQUIRED => StatusCodes.Status409Conflict,
        ErrorCode.DELIVERY_PROOF_ALREADY_CAPTURED => StatusCodes.Status409Conflict,

        ErrorCode.DELIVERY_PROOF_ASSET_TYPE_NOT_ALLOWED => StatusCodes.Status422UnprocessableEntity,
        ErrorCode.DELIVERY_PROOF_ASSET_TOO_LARGE => StatusCodes.Status422UnprocessableEntity,

        ErrorCode.CHAT_THREAD_NOT_FOUND => StatusCodes.Status404NotFound,

        ErrorCode.CHAT_MESSAGE_TEXT_REQUIRED => StatusCodes.Status422UnprocessableEntity,
        ErrorCode.CHAT_MESSAGE_TEXT_TOO_LONG => StatusCodes.Status422UnprocessableEntity,

        // 422, not 409: the payload names the wrong delivery; retrying later will not help.
        ErrorCode.REVIEW_DELIVERY_NOT_COMPLETED => StatusCodes.Status422UnprocessableEntity,
        ErrorCode.REVIEW_RATING_OUT_OF_RANGE => StatusCodes.Status422UnprocessableEntity,
        ErrorCode.REVIEW_TEXT_REQUIRED => StatusCodes.Status422UnprocessableEntity,
        ErrorCode.REVIEW_TEXT_TOO_LONG => StatusCodes.Status422UnprocessableEntity,

        ErrorCode.SHIFT_ALREADY_OPEN => StatusCodes.Status409Conflict,
        ErrorCode.SHIFT_NOT_OPEN => StatusCodes.Status409Conflict,

        ErrorCode.SHIFT_ENDED_BEFORE_STARTED => StatusCodes.Status422UnprocessableEntity,
        ErrorCode.SHIFT_OPEN_START_IN_FUTURE => StatusCodes.Status422UnprocessableEntity,
        ErrorCode.SHIFT_OVERLAPS_EXISTING => StatusCodes.Status409Conflict,

        // Check violations are 422 so a bad value gets the same status whether the validator or the
        // database catches it.
        ErrorCode.PERSISTENCE_UNIQUE_VIOLATION => StatusCodes.Status409Conflict,
        ErrorCode.PERSISTENCE_CHECK_VIOLATION => StatusCodes.Status422UnprocessableEntity,

        _ => throw new ArgumentOutOfRangeException(
            nameof(code),
            code,
            "No status is mapped for this error code. The status map is total: add an arm here "
                + "and a resource key in ErrorMessages.resx when minting a code."),
    };

    // For statuses the framework produced itself; anything unrecognised is a defect.
    public static ErrorCode DefaultCodeFor(int statusCode) => statusCode switch
    {
        StatusCodes.Status401Unauthorized => ErrorCode.AUTH_UNAUTHENTICATED,
        StatusCodes.Status403Forbidden => ErrorCode.AUTH_FORBIDDEN,
        StatusCodes.Status404NotFound => ErrorCode.COMMON_NOT_FOUND,
        StatusCodes.Status409Conflict => ErrorCode.COMMON_CONFLICT,
        StatusCodes.Status400BadRequest => ErrorCode.COMMON_VALIDATION_FAILED,
        StatusCodes.Status422UnprocessableEntity => ErrorCode.COMMON_VALIDATION_FAILED,
        _ => ErrorCode.COMMON_UNEXPECTED_ERROR,
    };
}
