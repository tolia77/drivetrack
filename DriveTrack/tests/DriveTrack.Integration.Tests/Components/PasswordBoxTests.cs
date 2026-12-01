using DriveTrack.Application.Common;
using DriveTrack.Web.Components.Pages.Admin;

namespace DriveTrack.Integration.Tests.Components;

public class PasswordBoxTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("   ")]
    [InlineData("\t")]
    public void A_box_the_administrator_did_not_fill_in_is_absent(string? typed)
    {
        var answer = PasswordBox.ToOptional(typed);

        Assert.False(answer.HasValue);
        Assert.Equal(Optional<string?>.Absent, answer);
    }

    [Fact]
    public void A_box_with_a_password_in_it_carries_that_password_untouched()
    {
        var answer = PasswordBox.ToOptional("New-Passw0rd");

        Assert.True(answer.HasValue);
        Assert.Equal("New-Passw0rd", answer.Value);
    }

    [Fact]
    public void A_password_that_merely_starts_or_ends_with_a_space_is_kept_as_typed()
    {
        // Whitespace is never trimmed from a password the caller typed.
        var answer = PasswordBox.ToOptional(" New-Passw0rd ");

        Assert.True(answer.HasValue);
        Assert.Equal(" New-Passw0rd ", answer.Value);
    }

    [Fact]
    public void The_two_answers_are_distinguishable()
    {
        Assert.NotEqual(PasswordBox.ToOptional(null), PasswordBox.ToOptional("New-Passw0rd"));
        Assert.NotEqual(PasswordBox.ToOptional(string.Empty), Optional<string?>.Present(null));
    }
}
