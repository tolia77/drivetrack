using DriveTrack.Application.Accounts.Clients;
using DriveTrack.Application.Accounts.Dispatchers;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;

namespace DriveTrack.Application.Tests.Accounts;

public class AccountAdministrationValidationTests
{
    private static readonly ClientAccountStateValidator ClientState = new();
    private static readonly DispatcherAccountStateValidator DispatcherState = new();
    private static readonly CreateDispatcherCommandValidator CreateDispatcher = new();

    [Fact]
    public async Task A_merged_client_that_changed_nothing_passes()
    {
        await ClientState.EnsureValidAsync(
            ValidClient(),
            TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_merged_client_with_no_password_passes()
    {
        await ClientState.EnsureValidAsync(
            ValidClient() with { Password = null },
            TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData("044 12")]
    [InlineData("044 123 45 67")]
    [InlineData("0441234567")]
    [InlineData("")]
    public async Task A_merged_client_phone_number_outside_E164_is_refused(string phoneNumber)
    {
        var failure = await Refuse(ClientState, ValidClient() with { PhoneNumber = phoneNumber });

        AssertField(failure, "PhoneNumber", nameof(ErrorCode.AUTH_PHONE_NUMBER_INVALID));
    }

    [Fact]
    public async Task Clearing_a_client_phone_number_is_refused_rather_than_written()
    {
        var failure = await Refuse(ClientState, ValidClient() with { PhoneNumber = null });

        AssertField(failure, "PhoneNumber", nameof(ErrorCode.AUTH_PHONE_NUMBER_INVALID));
    }

    [Fact]
    public async Task Clearing_a_client_name_is_refused()
    {
        var failure = await Refuse(ClientState, ValidClient() with { FirstName = null });

        AssertField(failure, "FirstName", nameof(ErrorCode.COMMON_FIELD_REQUIRED));
    }

    [Fact]
    public async Task An_over_long_client_name_is_refused()
    {
        var failure = await Refuse(
            ClientState,
            ValidClient() with { LastName = new string('я', 101) });

        AssertField(failure, "LastName", nameof(ErrorCode.AUTH_LAST_NAME_TOO_LONG));
    }

    [Fact]
    public async Task An_empty_password_the_caller_actually_sent_is_refused()
    {
        var failure = await Refuse(ClientState, ValidClient() with { Password = string.Empty });

        AssertField(failure, "Password", nameof(ErrorCode.AUTH_PASSWORD_TOO_WEAK));
    }

    [Fact]
    public async Task An_unbounded_password_is_refused_before_the_hasher_sees_it()
    {
        var failure = await Refuse(
            ClientState,
            ValidClient() with { Password = new string('a', 129) });

        AssertField(failure, "Password", nameof(ErrorCode.AUTH_PASSWORD_TOO_LONG));
    }

    [Theory]
    [InlineData("not-an-address")]
    [InlineData("")]
    [InlineData("@drivetrack.test")]
    public async Task A_merged_client_email_that_is_not_an_address_is_refused(string email)
    {
        var failure = await Refuse(ClientState, ValidClient() with { Email = email });

        AssertField(failure, "Email", nameof(ErrorCode.AUTH_EMAIL_INVALID));
    }

    [Fact]
    public async Task Clearing_a_client_email_is_refused_rather_than_written()
    {
        var failure = await Refuse(ClientState, ValidClient() with { Email = null });

        AssertField(failure, "Email", nameof(ErrorCode.AUTH_EMAIL_INVALID));
    }

    [Fact]
    public async Task A_merged_dispatcher_that_changed_nothing_passes()
    {
        await DispatcherState.EnsureValidAsync(
            ValidDispatcher(),
            TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_merged_dispatcher_with_a_blank_password_passes()
    {
        await DispatcherState.EnsureValidAsync(
            ValidDispatcher() with { Password = null },
            TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Clearing_a_dispatcher_name_is_refused()
    {
        var failure = await Refuse(DispatcherState, ValidDispatcher() with { LastName = null });

        AssertField(failure, "LastName", nameof(ErrorCode.COMMON_FIELD_REQUIRED));
    }

    [Fact]
    public async Task A_complete_dispatcher_creation_passes()
    {
        await CreateDispatcher.EnsureValidAsync(
            ValidCreate(),
            TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData("not-an-address")]
    [InlineData("")]
    [InlineData("@drivetrack.test")]
    public async Task Creating_a_dispatcher_without_a_usable_address_is_refused(string email)
    {
        var failure = await Refuse(CreateDispatcher, ValidCreate() with { Email = email });

        AssertField(failure, "Email", nameof(ErrorCode.AUTH_EMAIL_INVALID));
    }

    [Fact]
    public async Task Creating_a_dispatcher_without_a_password_is_refused()
    {
        var failure = await Refuse(CreateDispatcher, ValidCreate() with { Password = null });

        AssertField(failure, "Password", nameof(ErrorCode.AUTH_PASSWORD_TOO_WEAK));
    }

    [Fact]
    public async Task Creating_a_dispatcher_without_a_name_is_refused()
    {
        var failure = await Refuse(CreateDispatcher, ValidCreate() with { FirstName = " " });

        AssertField(failure, "FirstName", nameof(ErrorCode.COMMON_FIELD_REQUIRED));
    }

    [Fact]
    public async Task Every_message_is_an_error_code_name_rather_than_a_sentence()
    {
        var codes = Enum.GetNames<ErrorCode>().ToHashSet(StringComparer.Ordinal);

        var failures = new List<ValidationException>
        {
            await Refuse(ClientState, new ClientAccountState(null, null, null, string.Empty, null)),
            await Refuse(DispatcherState, new DispatcherAccountState(null, null, string.Empty)),
            await Refuse(CreateDispatcher, new CreateDispatcherCommand(null, null, null, null)),
        };

        var offenders = failures
            .SelectMany(failure => failure.FieldErrors)
            .Where(field => !codes.Contains(field.MessageKey))
            .Select(field => field.Field + ": " + field.MessageKey)
            .ToArray();

        Assert.Empty(offenders);
    }

    private static ClientAccountState ValidClient() =>
        new("Олена", "Петренко", "+380441234567", "New-Passw0rd", "olena@drivetrack.test");

    private static DispatcherAccountState ValidDispatcher() =>
        new("Ігор", "Ковальчук", "New-Passw0rd");

    private static CreateDispatcherCommand ValidCreate() =>
        new("Ігор", "Ковальчук", "dispatcher@drivetrack.test", "New-Passw0rd");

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
