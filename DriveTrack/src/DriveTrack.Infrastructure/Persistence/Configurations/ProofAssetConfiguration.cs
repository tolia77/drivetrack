using DriveTrack.Domain.Deliveries;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DriveTrack.Infrastructure.Persistence.Configurations;

internal sealed class ProofAssetConfiguration : IEntityTypeConfiguration<ProofAsset>
{
    public void Configure(EntityTypeBuilder<ProofAsset> builder)
    {
        // Named explicitly: with no DbSet, EF would take the singular type name.
        builder.ToTable("ProofAssets");

        builder.HasKey(asset => asset.Id);

        builder.Property(asset => asset.Kind)
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(asset => asset.StorageKey).HasMaxLength(512).IsRequired();
        builder.Property(asset => asset.ContentType).HasMaxLength(100).IsRequired();

        builder.HasOne<ProofOfDelivery>()
            .WithMany(proof => proof.Assets)
            .HasForeignKey(asset => asset.ProofOfDeliveryId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
