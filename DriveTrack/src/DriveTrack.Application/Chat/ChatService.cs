using System.Globalization;
using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Application.Accounts;
using DriveTrack.Application.Authorization;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Application.Drivers;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Chat;
using DriveTrack.Domain.Drivers;
using FluentValidation;

namespace DriveTrack.Application.Chat;

// Each public method calls the guard in its own body: GuardCoverageTests reads each method's IL.
public sealed class ChatService(
    IUnitOfWorkFactory unitOfWorkFactory,
    IAccessGuard accessGuard,
    ICurrentUser currentUser,
    IDriverService drivers,
    IValidator<SendMessageCommand> messageValidator,
    TimeProvider timeProvider) : IChatService
{
    private static readonly StringComparer UkrainianOrder =
        StringComparer.Create(CultureInfo.GetCultureInfo("uk-UA"), ignoreCase: false);

    public async Task<IReadOnlyList<ChatThreadSummary>> ListThreadsAsync(CancellationToken cancellationToken)
    {
        // Not delegated to the driver service's dispatcher check, which also admits admins; chat must not.
        accessGuard.RequireChatParticipant(null);

        var roster = await drivers.ListAllAsync(cancellationToken);

        return
        [
            .. roster
                .Select(driver => new ChatThreadSummary(
                    driver.Id,
                    PersonNames.Display(driver.FirstName, driver.LastName),
                    driver.VehicleModel,
                    driver.VehicleLicensePlate,
                    driver.OnDuty))
                // Ukrainian collation (ordinal puts Є, І, Ї before А); fixed culture for a stable
                // order, with the row id as tie-break so equal names don't reshuffle.
                .OrderBy(summary => summary.DriverName, UkrainianOrder)
                .ThenBy(summary => summary.DriverId.Value),
        ];
    }

    public async Task<ChatThread> GetThreadAsync(DriverId driverId, CancellationToken cancellationToken)
    {
        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var driver = await unitOfWork.Drivers.GetByIdAsync(driverId, cancellationToken);

        // Guard before the 404 so nothing, not even existence, is disclosed to a non-participant.
        accessGuard.RequireChatParticipant(driverId);

        RequireThread(driver, driverId);

        var messages = await unitOfWork.Messages.ListForDriverAsync(driverId, cancellationToken);

        var senders = await SenderNamesAsync(unitOfWork, messages, cancellationToken);

        return new ChatThread(
            driverId,
            await DriverNameAsync(unitOfWork, driver!, cancellationToken),
            [.. messages.Select(message => Map(message, senders))]);
    }

    public async Task<ChatMessage> SendAsync(SendMessageCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        var driver = await unitOfWork.Drivers.GetByIdAsync(command.DriverId, cancellationToken);

        accessGuard.RequireChatParticipant(command.DriverId);

        RequireThread(driver, command.DriverId);

        // Trimmed before validation so the validator judges the stored string.
        var trimmed = new SendMessageCommand(command.DriverId, command.Text?.Trim());

        await messageValidator.EnsureValidAsync(trimmed, cancellationToken);

        // Never a parameter: a sender the caller could name is one they could forge.
        var senderUserId = currentUser.UserId;

        var message = new Message
        {
            DriverId = command.DriverId,
            SenderUserId = senderUserId,
            Text = trimmed.Text!,
            SentAt = timeProvider.GetUtcNow(),
        };

        unitOfWork.Messages.Add(message);

        // Read before the commit: a failure after the row is stored would tell the sender it failed
        // while the message exists.
        var sender = await unitOfWork.Users.GetByIdAsync(senderUserId, cancellationToken);

        await unitOfWork.CommitAsync(cancellationToken);

        return new ChatMessage(
            message.Id,
            senderUserId.Value,
            sender?.DisplayName ?? string.Empty,
            message.SentAt,
            message.Text);
    }

    private static void RequireThread(Driver? driver, DriverId driverId)
    {
        if (driver is null)
        {
            throw new NotFoundException(
                ErrorCode.CHAT_THREAD_NOT_FOUND,
                "No driver exists with id " + driverId + ", so there is no conversation keyed on it.");
        }
    }

    private static async Task<Dictionary<UserId, string>> SenderNamesAsync(
        IUnitOfWork unitOfWork,
        IReadOnlyList<Message> messages,
        CancellationToken cancellationToken)
    {
        var senderUserIds = messages
            .Select(message => message.SenderUserId)
            .OfType<UserId>()
            .Distinct()
            .ToArray();

        var names = senderUserIds.ToDictionary(senderUserId => senderUserId, _ => string.Empty);

        foreach (var account in await unitOfWork.Users.ListByIdsAsync(senderUserIds, cancellationToken))
        {
            names[account.Id] = account.DisplayName;
        }

        return names;
    }

    private static async Task<string> DriverNameAsync(
        IUnitOfWork unitOfWork,
        Driver driver,
        CancellationToken cancellationToken)
    {
        var account = await unitOfWork.Users.GetByIdAsync(driver.UserId, cancellationToken);

        return account?.DisplayName ?? string.Empty;
    }

    private static ChatMessage Map(Message message, IReadOnlyDictionary<UserId, string> senders) =>
        new(
            message.Id,
            message.SenderUserId?.Value,
            message.SenderUserId is { } sender && senders.TryGetValue(sender, out var name)
                ? name
                : string.Empty,
            message.SentAt,
            message.Text);
}
