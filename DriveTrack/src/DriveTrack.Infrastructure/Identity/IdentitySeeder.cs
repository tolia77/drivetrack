using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Domain.Accounts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace DriveTrack.Infrastructure.Identity;

// Idempotent, so it runs on every startup. Blank or refused admin configuration logs a warning
// instead of failing, so the container still boots.
public sealed class IdentitySeeder(
    IUnitOfWorkFactory unitOfWorkFactory,
    IConfiguration configuration,
    ILogger<IdentitySeeder> logger)
{
    public const string EmailKey = "Admin:Email";

    public const string PasswordKey = "Admin:Password";

    public const string FirstNameKey = "Admin:FirstName";

    public const string LastNameKey = "Admin:LastName";

    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        await EnsureRolesAsync(cancellationToken);
        await EnsureAdminAsync(cancellationToken);
    }

    private async Task EnsureRolesAsync(CancellationToken cancellationToken)
    {
        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        foreach (var role in Enum.GetValues<UserRole>())
        {
            await unitOfWork.Users.EnsureRoleAsync(role, cancellationToken);
        }

        await unitOfWork.CommitAsync(cancellationToken);
    }

    private async Task EnsureAdminAsync(CancellationToken cancellationToken)
    {
        var email = configuration[EmailKey];
        var password = configuration[PasswordKey];

        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            logger.LogWarning(
                "No first administrator was seeded: set the Admin__Email and Admin__Password "
                    + "environment variables (see .env.example) to create one.");

            return;
        }

        // A second unit of work: Identity looks roles up with a query, which cannot see roles that
        // are only staged in the change tracker.
        await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);

        if (await unitOfWork.Users.EmailExistsAsync(email, cancellationToken))
        {
            logger.LogInformation("The first administrator already exists; nothing was seeded.");

            return;
        }

        try
        {
            await unitOfWork.Users.CreateAsync(
                new NewUserAccount(
                    NameOrDefault(FirstNameKey, "Адміністратор"),
                    NameOrDefault(LastNameKey, "Системи"),
                    email),
                password,
                UserRole.Admin,
                cancellationToken);

            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch (DriveTrackException failure)
        {
            logger.LogWarning(
                failure,
                "No first administrator was seeded: the configured Admin__Email or Admin__Password "
                    + "was refused ({ErrorCode}). Correct them and restart to create one.",
                failure.Code);

            return;
        }

        logger.LogInformation("Seeded the first administrator.");
    }

    // Blank must fall back too: compose forwards an unset variable as "", which ?? would accept.
    private string NameOrDefault(string key, string fallback)
    {
        var configured = configuration[key];

        return string.IsNullOrWhiteSpace(configured) ? fallback : configured;
    }
}
