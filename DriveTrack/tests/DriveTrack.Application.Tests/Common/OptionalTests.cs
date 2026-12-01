using DriveTrack.Application.Common;

namespace DriveTrack.Application.Tests.Common;

public class OptionalTests
{
    [Fact]
    public void The_default_value_is_absent()
    {
        // System.Text.Json passes default for an omitted parameter, so default must be absent.
        Optional<string?> uninitialized = default;

        Assert.False(uninitialized.HasValue);
        Assert.Equal(Optional<string?>.Absent, uninitialized);
    }

    [Fact]
    public void An_absent_value_cannot_be_read()
    {
        var absent = Optional<string?>.Absent;

        Assert.Throws<InvalidOperationException>(() => absent.Value);
    }

    [Fact]
    public void A_present_value_is_what_was_put_in_it()
    {
        var present = Optional<string?>.Present("New-Passw0rd");

        Assert.True(present.HasValue);
        Assert.Equal("New-Passw0rd", present.Value);
    }

    [Fact]
    public void A_present_null_is_present()
    {
        var cleared = Optional<string?>.Present(null);

        Assert.True(cleared.HasValue);
        Assert.Null(cleared.Value);
        Assert.NotEqual(Optional<string?>.Absent, cleared);
    }

    [Fact]
    public void Or_answers_the_stored_value_only_when_the_field_was_not_sent()
    {
        Assert.Equal("Петренко", Optional<string?>.Absent.Or("Петренко"));
        Assert.Equal("Коваль", Optional<string?>.Present("Коваль").Or("Петренко"));
        Assert.Null(Optional<string?>.Present(null).Or("Петренко"));
    }

    [Fact]
    public void Two_optionals_are_equal_when_they_say_the_same_thing()
    {
        Assert.Equal(Optional<string?>.Absent, Optional<string?>.Absent);
        Assert.Equal(Optional<string?>.Present("x"), Optional<string?>.Present("x"));
        Assert.Equal(Optional<string?>.Present(null), Optional<string?>.Present(null));

        Assert.NotEqual(Optional<string?>.Present("x"), Optional<string?>.Present("y"));
        Assert.NotEqual(Optional<string?>.Present("x"), Optional<string?>.Absent);
    }

    [Fact]
    public void Equality_is_by_value_through_every_route()
    {
        var left = Optional<int>.Present(7);
        var right = Optional<int>.Present(7);

        Assert.True(left == right);
        Assert.False(left != right);
        Assert.True(left.Equals((object)right));
        Assert.Equal(left.GetHashCode(), right.GetHashCode());

        Assert.False(left.Equals("not an optional"));
    }

    [Fact]
    public void A_record_carrying_optionals_compares_by_them()
    {
        var absentPassword = new Probe(Optional<string?>.Present("Олена"), Optional<string?>.Absent);
        var samePayload = new Probe(Optional<string?>.Present("Олена"), Optional<string?>.Absent);
        var clearedPassword = new Probe(
            Optional<string?>.Present("Олена"),
            Optional<string?>.Present(null));

        Assert.Equal(absentPassword, samePayload);
        Assert.NotEqual(absentPassword, clearedPassword);
    }

    private sealed record Probe(Optional<string?> FirstName, Optional<string?> Password);
}
