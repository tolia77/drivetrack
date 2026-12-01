using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Clients;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DriveTrack.Infrastructure.Persistence.Configurations;

internal sealed class ClientConfiguration : IEntityTypeConfiguration<Client>
{
    public void Configure(EntityTypeBuilder<Client> builder)
    {
        builder.ToTable("Clients");

        builder.HasKey(client => client.Id);
        builder.Property(client => client.Id).ValueGeneratedOnAdd();

        builder.Property(client => client.PhoneNumber).HasMaxLength(32).IsRequired();

        // The FK to asp_net_users is in the migration (see IdentityModelConfiguration); uniqueness lives here.
        builder.HasIndex(client => client.UserId).IsUnique();
    }
}
