using DriveTrack.Application.Common;

namespace DriveTrack.Application.Accounts.Dispatchers;

public sealed record UpdateDispatcherCommand(
    Optional<string?> FirstName,
    Optional<string?> LastName,
    Optional<string?> Password);
