using System.Linq.Expressions;
using DriveTrack.Infrastructure.Identity;

namespace DriveTrack.Infrastructure.Persistence.Repositories;

// Expression-tree twin of PersonNames.Display, so the display name can be used inside SQL.
internal static class AccountNames
{
    public static readonly Expression<Func<ApplicationUser, string>> Display =
        user => (user.FirstName + " " + user.LastName).Trim();
}
