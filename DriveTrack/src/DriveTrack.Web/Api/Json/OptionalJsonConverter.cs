using System.Text.Json;
using System.Text.Json.Serialization;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;

namespace DriveTrack.Web.Api.Json;

/// <summary>
/// An omitted property is absent (System.Text.Json passes default, which is Absent); a present
/// property, null included, is present.
/// </summary>
internal sealed class OptionalJsonConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert)
    {
        ArgumentNullException.ThrowIfNull(typeToConvert);

        return typeToConvert.IsGenericType
            && typeToConvert.GetGenericTypeDefinition() == typeof(Optional<>);
    }

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(typeToConvert);

        var wrapped = typeToConvert.GetGenericArguments()[0];

        return (JsonConverter)Activator.CreateInstance(
            typeof(OptionalJsonConverter<>).MakeGenericType(wrapped))!;
    }
}

internal sealed class OptionalJsonConverter<T> : JsonConverter<Optional<T>>
{
    // Required: otherwise the serializer turns a present null into default, i.e. absent.
    public override bool HandleNull => true;

    private static readonly bool CanHoldNull =
        Nullable.GetUnderlyingType(typeof(T)) is not null || !typeof(T).IsValueType;

    public override Optional<T> Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            if (CanHoldNull)
            {
                return Optional<T>.Present(default!);
            }

            // Refused rather than read as default(T) (e.g. mileage reset to zero). Not a JsonException:
            // that becomes suppressed model state, while this propagates to the middleware as a 422.
            // No field list: the converter never knows the property name.
            throw new ValidationException(
                ErrorCode.COMMON_VALIDATION_FAILED,
                "A null was sent for a field of non-nullable type " + typeof(T).Name + ".",
                []);
        }

        return Optional<T>.Present(JsonSerializer.Deserialize<T>(ref reader, options)!);
    }

    public override void Write(Utf8JsonWriter writer, Optional<T> value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);

        // A converter cannot omit a property, so absent is written as null.
        if (!value.HasValue)
        {
            writer.WriteNullValue();

            return;
        }

        JsonSerializer.Serialize(writer, value.Value, options);
    }
}
