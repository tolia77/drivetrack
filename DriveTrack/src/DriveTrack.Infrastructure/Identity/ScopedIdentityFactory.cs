using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DriveTrack.Infrastructure.Identity;

// AutoSaveChanges = false keeps Identity from committing on its own, so a user, its role row and
// its subtype row land in one unit-of-work transaction. Identity's collaborators are scoped, so each
// unit of work gets its own container scope (resolving from root throws in Development).
public sealed class ScopedIdentityFactory(IServiceScopeFactory scopeFactory)
{
    public ScopedIdentity Create(DbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var scope = scopeFactory.CreateScope();

        try
        {
            var services = scope.ServiceProvider;
            var describer = services.GetRequiredService<IdentityErrorDescriber>();
            var normalizer = services.GetRequiredService<ILookupNormalizer>();

            var userStore = new UserStore<ApplicationUser, IdentityRole<int>, DbContext, int>(context, describer)
            {
                AutoSaveChanges = false,
            };

            var roleStore = new RoleStore<IdentityRole<int>, DbContext, int>(context, describer)
            {
                AutoSaveChanges = false,
            };

            var users = new UserManager<ApplicationUser>(
                userStore,
                services.GetRequiredService<IOptions<IdentityOptions>>(),
                services.GetRequiredService<IPasswordHasher<ApplicationUser>>(),
                services.GetServices<IUserValidator<ApplicationUser>>(),
                services.GetServices<IPasswordValidator<ApplicationUser>>(),
                normalizer,
                describer,
                services,
                services.GetRequiredService<ILogger<UserManager<ApplicationUser>>>());

            var roles = new RoleManager<IdentityRole<int>>(
                roleStore,
                services.GetServices<IRoleValidator<IdentityRole<int>>>(),
                normalizer,
                describer,
                services.GetRequiredService<ILogger<RoleManager<IdentityRole<int>>>>());

            return new ScopedIdentity(scope, users, roles);
        }
        catch
        {
            // The caller never receives the result, so it can never dispose it.
            scope.Dispose();
            throw;
        }
    }
}

public sealed class ScopedIdentity : IDisposable
{
    private readonly IServiceScope _scope;

    internal ScopedIdentity(
        IServiceScope scope,
        UserManager<ApplicationUser> users,
        RoleManager<IdentityRole<int>> roles)
    {
        _scope = scope;
        Users = users;
        Roles = roles;
    }

    public UserManager<ApplicationUser> Users { get; }

    public RoleManager<IdentityRole<int>> Roles { get; }

    public void Dispose()
    {
        // Nested so a manager that throws on disposal cannot strand the scope and its pooled context.
        try
        {
            Users.Dispose();
        }
        finally
        {
            try
            {
                Roles.Dispose();
            }
            finally
            {
                _scope.Dispose();
            }
        }
    }
}
