using DriveTrack.Application.Accounts.Profile;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;

namespace DriveTrack.Application.Tests.Accounts;

public class SelfServiceValidationTests
{
    private static readonly ProfileStateValidator Profile = new();
    private static readonly ChangePasswordCommandValidator Password = new();
    private static readonly ChangeEmailCommandValidator Email = new();

    [Fact]
    public async Task A_merged_client_profile_that_changed_nothing_passes()
    {
        await Profile.EnsureValidAsync(
            ValidClient(),
            TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_merged_profile_with_no_client_row_and_no_phone_number_passes()
    {
        await Profile.EnsureValidAsync(
            ValidOther(),
            TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData("044 12")]
    [InlineData("044 123 45 67")]
    [InlineData("0441234567")]
    [InlineData("")]
    public async Task A_client_phone_number_outside_E164_is_refused(string phoneNumber)
    {
        var failure = await Refuse(Profile, ValidClient() with { PhoneNumber = phoneNumber });

        AssertField(failure, "PhoneNumber", nameof(ErrorCode.AUTH_PHONE_NUMBER_INVALID));
    }

    [Fact]
    public async Task Clearing_a_client_phone_number_is_refused_rather_than_written()
    {
        var failure = await Refuse(Profile, ValidClient() with { PhoneNumber = null });

        AssertField(failure, "PhoneNumber", nameof(ErrorCode.AUTH_PHONE_NUMBER_INVALID));
    }

    [Fact]
    public async Task A_phone_number_on_an_account_with_no_client_row_is_refused()
    {
        var failure = await Refuse(Profile, ValidOther() with { PhoneNumber = "+380441234567" });

        AssertField(failure, "PhoneNumber", nameof(ErrorCode.AUTH_PHONE_NUMBER_INVALID));
    }

    [Fact]
    public async Task Clearing_a_name_is_refused_whoever_sends_it()
    {
        var failure = await Refuse(Profile, ValidClient() with { FirstName = null });

        AssertField(failure, "FirstName", nameof(ErrorCode.COMMON_FIELD_REQUIRED));
    }

    [Fact]
    public async Task An_over_long_name_is_refused()
    {
        var failure = await Refuse(Profile, ValidOther() with { LastName = new string('я', 101) });

        AssertField(failure, "LastName", nameof(ErrorCode.AUTH_LAST_NAME_TOO_LONG));
    }

    [Fact]
    public async Task A_complete_password_change_passes()
    {
        await Password.EnsureValidAsync(
            ValidPassword(),
            TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_password_change_without_the_current_password_is_refused()
    {
        var failure = await Refuse(Password, ValidPassword() with { CurrentPassword = null });

        AssertField(failure, "CurrentPassword", nameof(ErrorCode.COMMON_FIELD_REQUIRED));
    }

    [Fact]
    public async Task A_password_change_with_no_new_password_is_refused()
    {
        var failure = await Refuse(Password, ValidPassword() with { NewPassword = string.Empty });

        AssertField(failure, "NewPassword", nameof(ErrorCode.AUTH_PASSWORD_TOO_WEAK));
    }

    [Fact]
    public async Task An_unbounded_new_password_is_refused_before_the_hasher_sees_it()
    {
        var failure = await Refuse(
            Password,
            ValidPassword() with
            {
                NewPassword = new string('a', 129),
                NewPasswordConfirmation = new string('a', 129),
            });

        AssertField(failure, "NewPassword", nameof(ErrorCode.AUTH_PASSWORD_TOO_LONG));
    }

    [Fact]
    public async Task A_confirmation_that_does_not_match_the_new_password_is_refused()
    {
        var failure = await Refuse(
            Password,
            ValidPassword() with { NewPasswordConfirmation = "Other-Passw0rd" });

        AssertField(
            failure,
            "NewPasswordConfirmation",
            nameof(ErrorCode.AUTH_PASSWORD_CONFIRMATION_MISMATCH));
    }

    [Fact]
    public async Task A_password_is_never_trimmed_on_its_way_through_the_rules()
    {
        var failure = await Refuse(
            Password,
            ValidPassword() with { NewPasswordConfirmation = " New-Passw0rd " });

        AssertField(
            failure,
            "NewPasswordConfirmation",
            nameof(ErrorCode.AUTH_PASSWORD_CONFIRMATION_MISMATCH));
    }

    [Fact]
    public async Task A_well_formed_address_passes()
    {
        await Email.EnsureValidAsync(
            new ChangeEmailCommand("olena@drivetrack.test"),
            TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData("not-an-address")]
    [InlineData("")]
    [InlineData("@drivetrack.test")]
    [InlineData(null)]
    public async Task An_address_that_is_not_one_is_refused(string? email)
    {
        var failure = await Refuse(Email, new ChangeEmailCommand(email));

        AssertField(failure, "Email", nameof(ErrorCode.AUTH_EMAIL_INVALID));
    }

    [Fact]
    public async Task An_over_long_address_is_refused()
    {
        var failure = await Refuse(
            Email,
            new ChangeEmailCommand(new string('a', 250) + "@drivetrack.test"));

        AssertField(failure, "Email", nameof(ErrorCode.AUTH_EMAIL_INVALID));
    }

    [Fact]
    public async Task Every_message_is_an_error_code_name_rather_than_a_sentence()
    {
        var codes = Enum.GetNames<ErrorCode>().ToHashSet(StringComparer.Ordinal);

        var failures = new List<ValidationException>
        {
            await Refuse(Profile, new ProfileState(null, null, null, IsClient: true)),
            await Refuse(Profile, new ProfileState(null, null, "+380441234567", IsClient: false)),
            await Refuse(Password, new ChangePasswordCommand(null, null, "mismatch")),
            await Refuse(Email, new ChangeEmailCommand(null)),
        };

        var offenders = failures
            .SelectMany(failure => failure.FieldErrors)
            .Where(field => !codes.Contains(field.MessageKey))
            .Select(field => field.Field + ": " + field.MessageKey)
            .ToArray();

        Assert.Empty(offenders);
    }

    private static ProfileState ValidClient() =>
        new("Олена", "Петренко", "+380441234567", IsClient: true);

    private static ProfileState ValidOther() =>
        new("Ігор", "Ковальчук", null, IsClient: false);

    private static ChangePasswordCommand ValidPassword() =>
        new("Passw0rd-Test", "New-Passw0rd", "New-Passw0rd");

    private static async Task<ValidationException> Refuse<T>(
        FluentValidation.IValidator<T> validator,
        T instance) =>
        await Assert.ThrowsAsync<ValidationException>(
            () => validator.EnsureValidAsync(
                instance,
                TestContext.Current.CancellationToken));

    private static void AssertField(ValidationException failure, string field, string messageKey)
    {
        Assert.Equal(ErrorCode.COMMON_VALIDATION_FAILED, failure.Code);
        Assert.Contains(
            failure.FieldErrors,
            error => error.Field == field && error.MessageKey == messageKey);
    }
}
