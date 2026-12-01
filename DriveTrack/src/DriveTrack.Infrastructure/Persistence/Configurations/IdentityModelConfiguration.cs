using DriveTrack.Domain.Accounts;
using DriveTrack.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DriveTrack.Infrastructure.Persistence.Configurations;

/// <summary>
/// The user-to-Client/Driver FKs are declared as SQL in the DomainModel migration: EF rejects a typed
/// <c>UserId</c> foreign key against Identity's plain <c>int</c> principal key.
/// </summary>
internal sealed class IdentityModelConfiguration :
    IEntityTypeConfiguration<ApplicationUser>,
    IEntityTypeConfiguration<IdentityUserRole<int>>
{
    public void Configure(EntityTypeBuilder<ApplicationUser> builder)
    {
        builder.Property(user => user.FirstName).HasMaxLength(100).IsRequired();
        builder.Property(user => user.LastName).HasMaxLength(100).IsRequired();
    }

    public void Configure(EntityTypeBuilder<IdentityUserRole<int>> builder)
    {
        // Identity's key is (user_id, role_id), which allows a second role; this index enforces exactly one.
        builder.HasIndex(userRole => userRole.UserId).IsUnique();
    }
}
