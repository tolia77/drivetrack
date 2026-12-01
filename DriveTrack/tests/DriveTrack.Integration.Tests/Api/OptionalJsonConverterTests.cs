using System.Text.Json;
using DriveTrack.Application.Common;
using DriveTrack.Web.Api.Json;

namespace DriveTrack.Integration.Tests.Api;

public class OptionalJsonConverterTests
{
    private static readonly JsonSerializerOptions Options = Build();

    [Fact]
    public void A_property_the_payload_omits_is_absent()
    {
        var body = JsonSerializer.Deserialize<Payload>("""{"other":"x"}""", Options)!;

        Assert.False(body.Field.HasValue);
        Assert.Equal(Optional<string?>.Absent, body.Field);
    }

    [Fact]
    public void A_property_present_and_null_is_present()
    {
        var body = JsonSerializer.Deserialize<Payload>("""{"field":null}""", Options)!;

        Assert.True(body.Field.HasValue);
        Assert.Null(body.Field.Value);
    }

    [Fact]
    public void A_property_present_with_a_value_carries_it_untouched()
    {
        var body = JsonSerializer.Deserialize<Payload>("""{"field":"Passw0rd!"}""", Options)!;

        Assert.True(body.Field.HasValue);
        Assert.Equal("Passw0rd!", body.Field.Value);
    }

    [Fact]
    public void The_two_cases_the_type_exists_to_separate_do_not_deserialize_alike()
    {
        // The whole point, in one assertion: remove HandleNull and both of these read as absent.
        var omitted = JsonSerializer.Deserialize<Payload>("""{}""", Options)!;
        var explicitly = JsonSerializer.Deserialize<Payload>("""{"field":null}""", Options)!;

        Assert.NotEqual(omitted.Field, explicitly.Field);
    }

    [Fact]
    public void Writing_an_absent_value_emits_null_rather_than_throwing()
    {
        // Must not touch Value, which throws when absent.
        var json = JsonSerializer.Serialize(new Payload(Optional<string?>.Absent, "x"), Options);

        Assert.Contains("\"field\":null", json, StringComparison.Ordinal);
    }

    private static JsonSerializerOptions Build()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);

        options.Converters.Add(new OptionalJsonConverterFactory());

        return options;
    }

    private sealed record Payload(Optional<string?> Field, string Other);
}
