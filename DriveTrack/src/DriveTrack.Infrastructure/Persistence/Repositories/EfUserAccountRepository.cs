using System.Globalization;
using DriveTrack.Application.Abstractions.Persistence;
using DriveTrack.Application.Accounts.Dispatchers;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Drivers;
using DriveTrack.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace DriveTrack.Infrastructure.Persistence.Repositories;

internal sealed class EfUserAccountRepository(AppDbContext context, ScopedIdentity identity)
    : IUserAccountRepository
{
    public async Task<UserAccount?> FindByEmailAsync(string email, CancellationToken cancellationToken)
    {
        var normalized = identity.Users.NormalizeEmail(email);

        var user = await context.Users
            .FirstOrDefaultAsync(candidate => candidate.NormalizedEmail == normalized, cancellationToken);

        return user is null ? null : await MapAsync(user, cancellationToken);
    }

    public async Task<UserAccount?> GetByIdAsync(UserId id, CancellationToken cancellationToken)
    {
        var user = await context.Users
            .FirstOrDefaultAsync(candidate => candidate.Id == id.Value, cancellationToken);

        return user is null ? null : await MapAsync(user, cancellationToken);
    }

    public async Task<UserAccount?> FindByClientIdAsync(
        ClientId clientId,
        CancellationToken cancellationToken)
    {
        // Two reads: a typed id's .Value cannot be read inside a query, so the client is materialized first.
        var client = await context.Clients
            .FirstOrDefaultAsync(candidate => candidate.Id == clientId, cancellationToken);

        if (client is null)
        {
            return null;
        }

        var userId = client.UserId.Value;

        var user = await context.Users
            .FirstOrDefaultAsync(candidate => candidate.Id == userId, cancellationToken);

        return user is null ? null : await MapAsync(user, cancellationToken);
    }

    public async Task<IReadOnlyList<UserAccount>> ListByIdsAsync(
        IReadOnlyCollection<UserId> userIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(userIds);

        if (userIds.Count == 0)
        {
            return [];
        }

        var ids = userIds.Select(id => id.Value).Distinct().ToArray();

        return await ListAccountsAsync(
            context.Users.Where(user => ids.Contains(user.Id)),
            cancellationToken);
    }

    public Task<bool> EmailExistsAsync(string email, CancellationToken cancellationToken)
    {
        // Compared as Identity stores it, so addresses differing only in case are one account.
        var normalized = identity.Users.NormalizeEmail(email);

        return context.Users.AnyAsync(
            candidate => candidate.NormalizedEmail == normalized,
            cancellationToken);
    }

    public async Task<UserAccount> CreateAsync(
        NewUserAccount account,
        string password,
        UserRole role,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(account);

        var user = new ApplicationUser
        {
            FirstName = account.FirstName,
            LastName = account.LastName,
            UserName = account.Email,
            Email = account.Email,
        };

        Throw(await identity.Users.CreateAsync(user, password));

        // Flush (not commit) here: the subtype row's foreign key is raw SQL, so EF cannot propagate a
        // temporary key to it, and AddToRoleAsync refuses a user whose key is still temporary.
        await FlushAsync(cancellationToken);

        Throw(await identity.Users.AddToRoleAsync(user, role.ToString()));

        return new UserAccount(
            new UserId(user.Id),
            user.FirstName,
            user.LastName,
            user.Email!,
            role,
            DriverId: null,
            ClientId: null);
    }

    public async Task DeleteAsync(UserId userId, CancellationToken cancellationToken)
    {
        var user = await context.Users
            .FirstOrDefaultAsync(candidate => candidate.Id == userId.Value, cancellationToken);

        if (user is null)
        {
            return;
        }

        // Staged, not saved (AutoSaveChanges is off). Dependent rows follow by the schema's cascades.
        Throw(await identity.Users.DeleteAsync(user));
    }

    public async Task<bool> VerifyPasswordAsync(
        UserId userId,
        string password,
        CancellationToken cancellationToken)
    {
        var user = await context.Users
            .FirstOrDefaultAsync(candidate => candidate.Id == userId.Value, cancellationToken);

        if (user is null)
        {
            return false;
        }

        return await identity.Users.CheckPasswordAsync(user, password);
    }

    public async Task EnsureRoleAsync(UserRole role, CancellationToken cancellationToken)
    {
        var name = role.ToString();

        if (await identity.Roles.RoleExistsAsync(name))
        {
            return;
        }

        Throw(await identity.Roles.CreateAsync(new IdentityRole<int>(name)));
    }

    public async Task<IReadOnlyList<UserAccount>> ListByRoleAsync(
        UserRole role,
        CancellationToken cancellationToken)
    {
        var roleName = role.ToString();

        var rows = await (
            from user in context.Users.AsNoTracking()
            join userRole in context.UserRoles on user.Id equals userRole.UserId
            join declared in context.Roles on userRole.RoleId equals declared.Id
            join driverRow in context.Drivers on user.Id equals (int)(object)driverRow.UserId into drivers
            from driver in drivers.DefaultIfEmpty()
            join clientRow in context.Clients on user.Id equals (int)(object)clientRow.UserId into clients
            from client in clients.DefaultIfEmpty()
            where declared.Name == roleName
            orderby user.LastName, user.FirstName, user.Id
            select new
            {
                user.Id,
                user.FirstName,
                user.LastName,
                user.Email,
                Driver = driver,
                Client = client,
            }).ToListAsync(cancellationToken);

        return
        [
            .. rows.Select(row => new UserAccount(
                new UserId(row.Id),
                row.FirstName,
                row.LastName,
                row.Email!,
                role,
                role == UserRole.Driver ? row.Driver?.Id : null,
                role == UserRole.Client ? row.Client?.Id : null)),
        ];
    }

    public async Task<IReadOnlyList<UserAccount>> ListByDriverIdsAsync(
        IReadOnlyCollection<DriverId> driverIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(driverIds);

        if (driverIds.Count == 0)
        {
            return [];
        }

        var keys = driverIds.Distinct().ToArray();

        var rows = await context.Drivers
            .AsNoTracking()
            .Where(driver => keys.Contains(driver.Id))
            .Join(
                context.Users,
                driver => (int)(object)driver.UserId,
                user => user.Id,
                (driver, user) => new
                {
                    DriverId = driver.Id,
                    user.Id,
                    user.FirstName,
                    user.LastName,
                    user.Email,
                })
            .ToListAsync(cancellationToken);

        return
        [
            .. rows.Select(row => new UserAccount(
                new UserId(row.Id),
                row.FirstName,
                row.LastName,
                row.Email!,
                UserRole.Driver,
                row.DriverId,
                ClientId: null)),
        ];
    }

    public async Task<IReadOnlyList<UserAccount>> ListByClientIdsAsync(
        IReadOnlyCollection<ClientId> clientIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(clientIds);

        if (clientIds.Count == 0)
        {
            return [];
        }

        var keys = clientIds.Distinct().ToArray();

        var rows = await context.Clients
            .AsNoTracking()
            .Where(client => keys.Contains(client.Id))
            .Join(
                context.Users,
                client => (int)(object)client.UserId,
                user => user.Id,
                (client, user) => new
                {
                    ClientId = client.Id,
                    user.Id,
                    user.FirstName,
                    user.LastName,
                    user.Email,
                })
            .ToListAsync(cancellationToken);

        return
        [
            .. rows.Select(row => new UserAccount(
                new UserId(row.Id),
                row.FirstName,
                row.LastName,
                row.Email!,
                UserRole.Client,
                DriverId: null,
                row.ClientId)),
        ];
    }

    public async Task<string?> FindSecurityStampAsync(UserId userId, CancellationToken cancellationToken)
    {
        // Projected so "no account" (null) and "no stamp" (empty string) stay distinct.
        var row = await context.Users
            .AsNoTracking()
            .Where(candidate => candidate.Id == userId.Value)
            .Select(candidate => new { candidate.SecurityStamp })
            .FirstOrDefaultAsync(cancellationToken);

        return row is null ? null : row.SecurityStamp ?? string.Empty;
    }

    public async Task<Paged<UserAccount>> ListDispatchersAsync(
        ListDispatchersQuery query,
        DispatcherSort? sort,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var roleName = nameof(UserRole.Dispatcher);

        var users =
            from user in context.Users.AsNoTracking()
            join userRole in context.UserRoles on user.Id equals userRole.UserId
            join declared in context.Roles on userRole.RoleId equals declared.Id
            where declared.Name == roleName
            select user;

        var descending = query.Descending;

        var page = await users.ToPageAsync(
            rows => sort switch
            {
                DispatcherSort.FirstName => rows.SortBy(user => user.FirstName, descending)
                    .ThenSortBy(user => user.Id, descending),
                DispatcherSort.Email => rows.SortBy(user => user.Email, descending)
                    .ThenSortBy(user => user.Id, descending),
                _ => rows.SortBy(user => user.LastName, descending)
                    .ThenSortBy(user => user.FirstName, descending)
                    .ThenSortBy(user => user.Id, descending),
            },
            query.Offset,
            query.Limit,
            cancellationToken);

        return page.Map(user => new UserAccount(
            new UserId(user.Id),
            user.FirstName,
            user.LastName,
            user.Email!,
            UserRole.Dispatcher,
            DriverId: null,
            ClientId: null));
    }

    public async Task UpdateNameAsync(
        UserId userId,
        string firstName,
        string lastName,
        CancellationToken cancellationToken)
    {
        var user = await RequiredAsync(userId, cancellationToken);

        // Staged directly, not through UserManager.UpdateAsync: its Attach resets the concurrency
        // stamp's original value, so a second Identity update call in one unit of work fails as a
        // false concurrency conflict. SetPasswordAsync spends that one call.
        user.FirstName = firstName;
        user.LastName = lastName;
    }

    public async Task SetPasswordAsync(
        UserId userId,
        string password,
        CancellationToken cancellationToken)
    {
        var user = await RequiredAsync(userId, cancellationToken);

        // AddPasswordAsync applies the strength policy and hasher and rolls the security stamp, which
        // ends cookie sessions. It refuses a user who has a password, so the hash is cleared by
        // assignment (RemovePasswordAsync would be a second update call; see UpdateNameAsync).
        // If it throws, the caller must not commit, or the null hash would be stored.
        user.PasswordHash = null;

        Throw(await identity.Users.AddPasswordAsync(user, password));
    }

    public async Task SetEmailAsync(UserId userId, string email, CancellationToken cancellationToken)
    {
        var user = await RequiredAsync(userId, cancellationToken);

        // Staged directly, for the reason in UpdateNameAsync. The user-name pair matters most:
        // user_name_index is the only unique index here, so it is the race backstop for an address.
        // Normalized through Identity so it matches what EmailExistsAsync compares.
        user.Email = email;
        user.NormalizedEmail = identity.Users.NormalizeEmail(email);
        user.UserName = email;
        user.NormalizedUserName = identity.Users.NormalizeName(email);
    }

    private async Task<ApplicationUser> RequiredAsync(UserId userId, CancellationToken cancellationToken)
    {
        var user = await context.Users
            .FirstOrDefaultAsync(candidate => candidate.Id == userId.Value, cancellationToken);

        return user ?? throw new NotFoundException(
            ErrorCode.COMMON_NOT_FOUND,
            "No user exists with id " + userId.Value.ToString(CultureInfo.InvariantCulture) + ".");
    }

    // Flushes inside the transaction, translating constraint errors as UnitOfWork.CommitAsync does.
    private async Task FlushAsync(CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception)
        {
            var translated = PostgresConstraintTranslator.Translate(exception);

            if (ReferenceEquals(translated, exception))
            {
                throw;
            }

            throw translated;
        }
    }

    private async Task<IReadOnlyList<UserAccount>> ListAccountsAsync(
        IQueryable<ApplicationUser> users,
        CancellationToken cancellationToken)
    {
        var rows = await users
            .AsNoTracking()
            .Select(user => new AccountRow
            {
                Id = user.Id,
                FirstName = user.FirstName,
                LastName = user.LastName,
                Email = user.Email!,
                RoleName = (
                    from userRole in context.UserRoles
                    join declared in context.Roles on userRole.RoleId equals declared.Id
                    where userRole.UserId == user.Id
                    select declared.Name).FirstOrDefault(),
                DriverId = context.Drivers
                    .Where(driver => (int)(object)driver.UserId == user.Id)
                    .Select(driver => (DriverId?)driver.Id)
                    .FirstOrDefault(),
                ClientId = context.Clients
                    .Where(client => (int)(object)client.UserId == user.Id)
                    .Select(client => (ClientId?)client.Id)
                    .FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);

        return
        [
            .. rows.Select(row =>
            {
                var role = ParseRole(row.Id, row.RoleName);

                return new UserAccount(
                    new UserId(row.Id),
                    row.FirstName,
                    row.LastName,
                    row.Email,
                    role,
                    role == UserRole.Driver ? row.DriverId : null,
                    role == UserRole.Client ? row.ClientId : null);
            }),
        ];
    }

    // A row breaking the one-role invariant is a defect, so it throws rather than guessing.
    private static UserRole ParseRole(int userId, string? roleName) =>
        roleName is not null && Enum.TryParse<UserRole>(roleName, ignoreCase: false, out var role)
            ? role
            : throw new InvalidOperationException(
                "User " + userId.ToString(CultureInfo.InvariantCulture)
                    + " holds no recognised role; exactly one is required.");

    private async Task<UserAccount> MapAsync(ApplicationUser user, CancellationToken cancellationToken)
    {
        var roleName = await (
            from userRole in context.UserRoles
            join declared in context.Roles on userRole.RoleId equals declared.Id
            where userRole.UserId == user.Id
            select declared.Name).FirstOrDefaultAsync(cancellationToken);

        var role = ParseRole(user.Id, roleName);

        var userId = new UserId(user.Id);
        DriverId? driverId = null;
        ClientId? clientId = null;

        if (role == UserRole.Driver)
        {
            var driver = await context.Drivers
                .FirstOrDefaultAsync(candidate => candidate.UserId == userId, cancellationToken);

            driverId = driver?.Id;
        }
        else if (role == UserRole.Client)
        {
            var client = await context.Clients
                .FirstOrDefaultAsync(candidate => candidate.UserId == userId, cancellationToken);

            clientId = client?.Id;
        }

        return new UserAccount(
            userId,
            user.FirstName,
            user.LastName,
            user.Email!,
            role,
            driverId,
            clientId);
    }

    private static void Throw(IdentityResult result)
    {
        if (result.Succeeded)
        {
            return;
        }

        var codes = result.Errors.Select(error => error.Code).ToArray();
        var detail = string.Join(", ", result.Errors.Select(error => error.Code + ": " + error.Description));

        if (Array.Exists(
                codes,
                code => code.Equals("DuplicateEmail", StringComparison.Ordinal)
                    || code.Equals("DuplicateUserName", StringComparison.Ordinal)))
        {
            throw new ConflictException(ErrorCode.AUTH_EMAIL_ALREADY_IN_USE, detail);
        }

        if (Array.Exists(codes, code => code.StartsWith("Password", StringComparison.Ordinal)))
        {
            throw new ValidationException(
                ErrorCode.COMMON_VALIDATION_FAILED,
                detail,
                [new FieldError("Password", nameof(ErrorCode.AUTH_PASSWORD_TOO_WEAK))]);
        }

        if (Array.Exists(
                codes,
                code => code.Equals("InvalidEmail", StringComparison.Ordinal)
                    || code.Equals("InvalidUserName", StringComparison.Ordinal)))
        {
            throw new ValidationException(
                ErrorCode.COMMON_VALIDATION_FAILED,
                detail,
                [new FieldError("Email", nameof(ErrorCode.AUTH_EMAIL_INVALID))]);
        }

        throw new ValidationException(ErrorCode.COMMON_VALIDATION_FAILED, detail, []);
    }

    // Populated by an object initializer so EF can translate queries over it.
    private sealed class AccountRow
    {
        public int Id { get; init; }

        public string FirstName { get; init; } = string.Empty;

        public string LastName { get; init; } = string.Empty;

        public string Email { get; init; } = string.Empty;

        public string? RoleName { get; init; }

        public DriverId? DriverId { get; init; }

        public ClientId? ClientId { get; init; }
    }
}
