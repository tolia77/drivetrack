using DriveTrack.Application.Common;

namespace DriveTrack.Application.Accounts.Clients;

public sealed record UpdateClientCommand(
    Optional<string?> FirstName,
    Optional<string?> LastName,
    Optional<string?> PhoneNumber,
    Optional<string?> Password,
    Optional<string?> Email);
