using DriveTrack.Application.Accounts.Clients;
using DriveTrack.Application.Common;

namespace DriveTrack.Web.Components.Pages.Admin;

internal sealed class ClientEditForm
{
    public string? FirstName { get; set; }

    public string? LastName { get; set; }

    public string? Email { get; set; }

    public string? PhoneNumber { get; set; }

    public string? Password { get; set; }

    // Every stored field is carried: an untouched box must resend its value, and an empty address is refused, not read as unchanged.
    public void Fill(ClientAccount client)
    {
        ArgumentNullException.ThrowIfNull(client);

        FirstName = client.FirstName;
        LastName = client.LastName;
        Email = client.Email;
        PhoneNumber = client.PhoneNumber;
        Password = null;
    }

    // Named arguments: the last two parameters are both Optional<string?>, so transposing them would still compile.
    public UpdateClientCommand ToCommand() =>
        new(
            FirstName: Optional<string?>.Present(FirstName),
            LastName: Optional<string?>.Present(LastName),
            PhoneNumber: Optional<string?>.Present(PhoneNumber),
            Password: PasswordBox.ToOptional(Password),
            Email: Optional<string?>.Present(Email));
}
