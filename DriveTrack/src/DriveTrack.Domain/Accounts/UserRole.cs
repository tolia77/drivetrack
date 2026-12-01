namespace DriveTrack.Domain.Accounts;

/// <summary>
/// One role per user. Member names are stored as the Identity role names and claim values, never
/// as ordinals.
/// </summary>
public enum UserRole
{
    Admin,

    Dispatcher,

    Driver,

    Client,
}
