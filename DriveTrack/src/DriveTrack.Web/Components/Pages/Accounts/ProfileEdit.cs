using DriveTrack.Application.Accounts.Profile;
using DriveTrack.Application.Common;

namespace DriveTrack.Web.Components.Pages.Accounts;

internal static class ProfileEdit
{
    // Phone is Absent for non-clients: they have no row to store it in, and sending the field at all is refused.
    public static UpdateProfileCommand ToProfileCommand(
        string? firstName,
        string? lastName,
        string? phoneNumber,
        bool isClient) =>
        new(
            Optional<string?>.Present(firstName),
            Optional<string?>.Present(lastName),
            isClient ? Optional<string?>.Present(phoneNumber) : Optional<string?>.Absent);
}

internal sealed class ProfileEditForm
{
    public string? FirstName { get; set; }

    public string? LastName { get; set; }

    public string? PhoneNumber { get; set; }

    public string? Email { get; set; }

    public string? CurrentPassword { get; set; }

    public string? NewPassword { get; set; }

    public string? NewPasswordConfirmation { get; set; }

    // The email box is filled by its own dialog; password boxes are never pre-filled.
    public void Fill(UserProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        FirstName = profile.FirstName;
        LastName = profile.LastName;
        PhoneNumber = profile.PhoneNumber;
    }

    public void ClearPasswords()
    {
        CurrentPassword = null;
        NewPassword = null;
        NewPasswordConfirmation = null;
    }
}
