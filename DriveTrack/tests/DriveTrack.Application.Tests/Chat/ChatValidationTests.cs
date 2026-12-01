using DriveTrack.Application.Chat;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Domain.Drivers;

namespace DriveTrack.Application.Tests.Chat;

public class ChatValidationTests
{
    private static readonly DriverId Thread = new(7);

    [Fact]
    public void A_message_with_text_is_accepted()
    {
        Assert.Empty(Failures("привіт"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void A_message_with_no_text_is_refused_naming_the_field(string? text)
    {
        Assert.Contains(nameof(SendMessageCommand.Text), Failures(text));
        Assert.Contains(nameof(ErrorCode.CHAT_MESSAGE_TEXT_REQUIRED), Keys(text));
    }

    [Fact]
    public void A_message_of_nothing_but_spaces_is_refused_as_empty()
    {
        Assert.Contains(nameof(ErrorCode.CHAT_MESSAGE_TEXT_REQUIRED), Keys("   ".Trim()));
    }

    [Fact]
    public void A_message_of_exactly_the_column_width_is_accepted()
    {
        Assert.Empty(Failures(new string('я', SendMessageCommandValidator.TextMaximumLength)));
    }

    [Fact]
    public void A_message_one_character_wider_than_the_column_is_refused_before_the_commit()
    {
        var text = new string('я', SendMessageCommandValidator.TextMaximumLength + 1);

        Assert.Contains(nameof(SendMessageCommand.Text), Failures(text));
        Assert.Contains(nameof(ErrorCode.CHAT_MESSAGE_TEXT_TOO_LONG), Keys(text));
    }

    private static string[] Failures(string? text) =>
    [
        .. Validate(text).Select(failure => failure.PropertyName).Distinct(StringComparer.Ordinal),
    ];

    private static string[] Keys(string? text) =>
    [
        .. Validate(text).Select(failure => failure.ErrorMessage).Distinct(StringComparer.Ordinal),
    ];

    private static IEnumerable<FluentValidation.Results.ValidationFailure> Validate(string? text) =>
        new SendMessageCommandValidator()
            .Validate(new SendMessageCommand(Thread, text))
            .Errors;
}
