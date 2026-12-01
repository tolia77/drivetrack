using FluentValidation;

using DriveTrack.Application.Common.Errors;

namespace DriveTrack.Application.Common;

public static class ValidatorExtensions
{
    // Not named ValidateAndThrowAsync: FluentValidation's method of that name throws an exception without an ErrorCode.
    public static async Task EnsureValidAsync<T>(
        this IValidator<T> validator,
        T instance,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(validator);

        var result = await validator.ValidateAsync(instance, cancellationToken);

        if (result.IsValid)
        {
            return;
        }

        // Messages are resource keys, resolved by the adapter like error codes.
        var fieldErrors = result.Errors
            .Select(failure => new FieldError(failure.PropertyName, failure.ErrorMessage))
            .ToArray();

        throw new Errors.ValidationException(
            ErrorCode.COMMON_VALIDATION_FAILED,
            "Validation of " + typeof(T).Name + " failed on: "
                + string.Join(", ", fieldErrors.Select(field => field.Field)),
            fieldErrors);
    }
}
