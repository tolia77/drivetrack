using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace DriveTrack.Web.Api.Envelope;

/// <summary>
/// With the model-state filter suppressed, an unbound body reaches the action as null and would
/// become a 500; this turns it into a 422 validation failure. Because every [Authorize] here is
/// bare, an unauthorized caller with a bad body gets this 422 before the guard's 403, which leaks
/// nothing about stored state.
/// </summary>
internal sealed class RequestBodyBindingFilter : IActionFilter
{
    private const string JsonPathPrefix = "$.";

    public void OnActionExecuting(ActionExecutingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        foreach (var parameter in context.ActionDescriptor.Parameters)
        {
            if (parameter.BindingInfo?.BindingSource?.CanAcceptDataFrom(BindingSource.Body) != true)
            {
                continue;
            }

            // A failed binding omits the argument; the null arm covers a literal `null` body.
            if (context.ActionArguments.TryGetValue(parameter.Name, out var argument)
                && argument is not null)
            {
                continue;
            }

            throw new ValidationException(
                ErrorCode.COMMON_VALIDATION_FAILED,
                "The request body for parameter '"
                    + parameter.Name
                    + "' of "
                    + context.ActionDescriptor.DisplayName
                    + " could not be bound: it was absent, malformed, or carried a field of the "
                    + "wrong JSON type.",
                FieldsFrom(context.ModelState));
        }
    }

    public void OnActionExecuted(ActionExecutedContext context)
    {
    }

    // Only the JSON path is taken; parser messages stay off the wire.
    private static List<FieldError> FieldsFrom(ModelStateDictionary modelState)
    {
        var fields = new List<FieldError>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var entry in modelState)
        {
            if (!entry.Key.StartsWith(JsonPathPrefix, StringComparison.Ordinal))
            {
                continue;
            }

            var field = entry.Key[JsonPathPrefix.Length..];

            // Already wire-spelled; EnvelopeWriter's naming policy leaves it unchanged.
            if (field.Length > 0 && seen.Add(field))
            {
                fields.Add(new FieldError(field, nameof(ErrorCode.COMMON_VALIDATION_FAILED)));
            }
        }

        return fields;
    }
}
