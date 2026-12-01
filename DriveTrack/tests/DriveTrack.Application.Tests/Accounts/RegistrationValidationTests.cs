using DriveTrack.Application.Accounts.Authentication;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;

namespace DriveTrack.Application.Tests.Accounts;

public class RegistrationValidationTests
{
    private static readonly RegisterClientCommandValidator Registration = new();
    private static readonly SignInCommandValidator SignIn = new();

    [Fact]
    public async Task A_complete_registration_passes()
    {
        await Registration.EnsureValidAsync(Valid(), TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData("044 123 45 67")]
    [InlineData("0441234567")]
    [InlineData("+0441234567")]
    [InlineData("+38044123456789012")]
    [InlineData("")]
    public async Task A_phone_number_outside_E164_is_refused(string phoneNumber)
    {
        var failure = await Refuse(Valid() with { PhoneNumber = phoneNumber });

        AssertField(failure, "PhoneNumber", nameof(ErrorCode.AUTH_PHONE_NUMBER_INVALID));
    }

    [Theory]
    [InlineData("+380441234567")]
    [InlineData("+15551234567")]
    public async Task An_E164_phone_number_is_accepted(string phoneNumber)
    {
        await Registration.EnsureValidAsync(
            Valid() with { PhoneNumber = phoneNumber },
            TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_mismatched_confirmation_is_refused()
    {
        var failure = await Refuse(Valid() with { PasswordConfirmation = "Something-Else-9" });

        AssertField(failure, "PasswordConfirmation", nameof(ErrorCode.AUTH_PASSWORD_CONFIRMATION_MISMATCH));
    }

    [Theory]
    [InlineData("not-an-address")]
    [InlineData("")]
    public async Task A_malformed_email_is_refused(string email)
    {
        var failure = await Refuse(Valid() with { Email = email });

        AssertField(failure, "Email", nameof(ErrorCode.AUTH_EMAIL_INVALID));
    }

    [Fact]
    public async Task A_missing_password_is_refused_with_the_weak_password_key()
    {
        var failure = await Refuse(Valid() with { Password = "", PasswordConfirmation = "" });

        AssertField(failure, "Password", nameof(ErrorCode.AUTH_PASSWORD_TOO_WEAK));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task A_missing_name_is_refused(string? firstName)
    {
        var failure = await Refuse(Valid() with { FirstName = firstName });

        AssertField(failure, "FirstName", nameof(ErrorCode.COMMON_FIELD_REQUIRED));
    }

    [Fact]
    public async Task A_name_beyond_the_column_length_is_refused()
    {
        var failure = await Refuse(Valid() with { LastName = new string('я', 101) });

        AssertField(failure, "LastName", nameof(ErrorCode.AUTH_LAST_NAME_TOO_LONG));
    }

    [Fact]
    public async Task An_email_beyond_the_column_length_is_refused()
    {
        var local = new string('a', RegisterClientCommandValidator.EmailMaximumLength);
        var failure = await Refuse(Valid() with { Email = local + "@drivetrack.test" });

        AssertField(failure, "Email", nameof(ErrorCode.AUTH_EMAIL_INVALID));
    }

    [Fact]
    public async Task A_phone_number_beyond_the_column_length_is_refused()
    {
        var failure = await Refuse(Valid() with
        {
            PhoneNumber = "+" + new string('1', RegisterClientCommandValidator.PhoneNumberMaximumLength),
        });

        AssertField(failure, "PhoneNumber", nameof(ErrorCode.AUTH_PHONE_NUMBER_INVALID));
    }

    [Fact]
    public async Task An_unbounded_password_is_refused_before_it_reaches_the_hasher()
    {
        var long_ = new string('p', RegisterClientCommandValidator.PasswordMaximumLength + 1);
        var failure = await Refuse(Valid() with { Password = long_, PasswordConfirmation = long_ });

        AssertField(failure, "Password", nameof(ErrorCode.AUTH_PASSWORD_TOO_LONG));
    }

    [Fact]
    public async Task Sign_in_bounds_the_email_but_leaves_the_password_ceiling_to_the_service()
    {
        var failure = await Assert.ThrowsAsync<ValidationException>(() =>
            SignIn.EnsureValidAsync(
                new SignInCommand(
                    new string('a', RegisterClientCommandValidator.EmailMaximumLength + 1),
                    new string('p', RegisterClientCommandValidator.PasswordMaximumLength + 1)),
                TestContext.Current.CancellationToken));

        AssertField(failure, "Email", nameof(ErrorCode.AUTH_EMAIL_INVALID));
        Assert.DoesNotContain(failure.FieldErrors, field => field.Field == "Password");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task Sign_in_refuses_a_missing_password_as_a_required_field(string? password)
    {
        var failure = await Assert.ThrowsAsync<ValidationException>(() =>
            SignIn.EnsureValidAsync(
                new SignInCommand("olena@drivetrack.test", password),
                TestContext.Current.CancellationToken));

        AssertField(failure, "Password", nameof(ErrorCode.COMMON_FIELD_REQUIRED));
    }

    [Fact]
    public async Task Every_offending_field_is_reported_not_only_the_first()
    {
        var failure = await Refuse(new RegisterClientCommand(null, null, "nope", "0441234567", "", "x"));

        Assert.Equal(ErrorCode.COMMON_VALIDATION_FAILED, failure.Code);
        Assert.True(failure.FieldErrors.Count >= 4, "Expected every offending field to be reported.");
    }

    [Theory]
    [InlineData(null, "Passw0rd!")]
    [InlineData("", "Passw0rd!")]
    public async Task Sign_in_refuses_a_missing_email(string? email, string password)
    {
        var failure = await Assert.ThrowsAsync<ValidationException>(() =>
            SignIn.EnsureValidAsync(
                new SignInCommand(email, password),
                TestContext.Current.CancellationToken));

        AssertField(failure, "Email", nameof(ErrorCode.AUTH_EMAIL_INVALID));
    }

    [Fact]
    public async Task Sign_in_accepts_any_well_formed_pair()
    {
        // Deliberately thin: stricter rules would reveal whether the named account exists.
        await SignIn.EnsureValidAsync(
            new SignInCommand("unknown@drivetrack.test", "whatever"),
            TestContext.Current.CancellationToken);
    }

    private static RegisterClientCommand Valid() => new(
        "Олена",
        "Петренко",
        "olena@drivetrack.test",
        "+380441234567",
        "Passw0rd!",
        "Passw0rd!");

    private static Task<ValidationException> Refuse(RegisterClientCommand command) =>
        Assert.ThrowsAsync<ValidationException>(() =>
            Registration.EnsureValidAsync(
                command,
                TestContext.Current.CancellationToken));

    private static void AssertField(ValidationException failure, string field, string messageKey)
    {
        Assert.Equal(ErrorCode.COMMON_VALIDATION_FAILED, failure.Code);
        Assert.Contains(
            failure.FieldErrors,
            error => error.Field == field && error.MessageKey == messageKey);
    }
}
