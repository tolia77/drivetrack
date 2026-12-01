using DriveTrack.Application.Notifications;

namespace DriveTrack.Application.Tests.Notifications;

public class NotificationLogValidationTests
{
    private const int Maximum = ListNotificationAttemptsQueryValidator.MaximumLimit;

    [Theory]
    [InlineData(0, Maximum, true)]
    [InlineData(0, 1, true)]
    [InlineData(Maximum / 2, Maximum, true)]
    [InlineData(-1, Maximum, false)]
    [InlineData(0, 0, false)]
    [InlineData(0, Maximum + 1, false)]
    public void The_paging_parameters_are_validated_before_a_query_is_built(
        int offset,
        int limit,
        bool valid)
    {
        var result = new ListNotificationAttemptsQueryValidator()
            .Validate(new ListNotificationAttemptsQuery(offset, limit));

        Assert.Equal(valid, result.IsValid);
    }
}
