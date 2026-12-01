using System.Text.Json;
using System.Text.Json.Serialization;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Drivers;

namespace DriveTrack.Web.Api.Json;

/// <summary>Writes typed ids as bare numbers instead of {"value":3}.</summary>
internal sealed class TypedIdJsonConverter<T>(Func<int, T> wrap, Func<T, int> unwrap) : JsonConverter<T>
    where T : struct
{
    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        wrap(reader.GetInt32());

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);

        writer.WriteNumberValue(unwrap(value));
    }
}

/// <summary>Shared by MVC and SignalR so their JSON cannot drift.</summary>
internal static class WireJson
{
    public static void Configure(JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        options.Converters.Add(new JsonStringEnumConverter());
        AddTypedIds(options);
    }

    public static void AddTypedIds(JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        options.Converters.Add(new TypedIdJsonConverter<UserId>(value => new UserId(value), id => id.Value));
        options.Converters.Add(new TypedIdJsonConverter<DriverId>(value => new DriverId(value), id => id.Value));
        options.Converters.Add(new TypedIdJsonConverter<ClientId>(value => new ClientId(value), id => id.Value));
    }
}
