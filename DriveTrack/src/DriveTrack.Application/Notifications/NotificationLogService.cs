using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Application.Authorization;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Domain.Notifications;
using FluentValidation;

namespace DriveTrack.Application.Notifications;

public sealed class NotificationLogService(
    IUnitOfWorkFactory unitOfWorkFactory,
    IAccessGuard accessGuard,
    IValidator<ListNotificationAttemptsQuery> listValidator) : INotificationLogService
{
    public async Task<Paged<NotificationAttemptSummary>> ListAsync(
        ListNotificationAttemptsQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        // Inline, not in a helper: the guard-coverage gate reads this method's IL and does not follow calls.
        // Admin rather than Dispatcher: admins pass every check, so Dispatcher would admit both.
        accessGuard.RequireRole(UserRole.Admin);

        await listValidator.EnsureValidAsync(query, cancellationToken);

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var attempts = await unitOfWork.NotificationAttempts.ListAsync(
            query,
            ListSort.Parse<NotificationSort>(query.Sort),
            cancellationToken);

        return attempts.Map(Summary);
    }

    private static NotificationAttemptSummary Summary(NotificationAttempt attempt) =>
        new(
            attempt.Id,
            attempt.DeliveryId,
            attempt.Kind,
            attempt.Recipient,
            attempt.AttemptedAt,
            attempt.Outcome,
            attempt.Error);
}
