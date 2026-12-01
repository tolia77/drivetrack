using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;

namespace DriveTrack.Application.Accounts.Profile;

internal static class EmailChange
{
    // The unchanged case must be answered first: EmailExistsAsync is true for the caller's own address.
    // OrdinalIgnoreCase agrees with Identity's upper-invariant normalizer, which Application can't reach.
    public static async Task<string> ApplyAsync(
        IUnitOfWork unitOfWork,
        UserAccount account,
        string email,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(unitOfWork);
        ArgumentNullException.ThrowIfNull(account);

        var requested = email.Trim();

        if (string.Equals(requested, account.Email, StringComparison.OrdinalIgnoreCase))
        {
            // The stored spelling is kept: re-casing an address is not a change.
            return account.Email;
        }

        // The race backstop is the unique user_name_index (email_index is not unique), which only works
        // because SetEmailAsync also writes the user name; a lost race is PERSISTENCE_UNIQUE_VIOLATION, also 409.
        if (await unitOfWork.Users.EmailExistsAsync(requested, cancellationToken))
        {
            throw new ConflictException(
                ErrorCode.AUTH_EMAIL_ALREADY_IN_USE,
                "Another account already holds the submitted email address.");
        }

        await unitOfWork.Users.SetEmailAsync(account.Id, requested, cancellationToken);

        return requested;
    }
}
