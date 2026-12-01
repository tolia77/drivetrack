using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Domain.Reviews;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DriveTrack.Infrastructure.Persistence.Configurations;

internal sealed class ReviewConfiguration : IEntityTypeConfiguration<Review>
{
    public void Configure(EntityTypeBuilder<Review> builder)
    {
        builder.ToTable(
            "Reviews",
            table => table.HasCheckConstraint("CK_Reviews_Rating", "rating >= 1 AND rating <= 5"));

        builder.HasKey(review => review.Id);

        builder.Property(review => review.Text).HasMaxLength(2000).IsRequired();

        // One-to-one produces the unique index that enforces one review per delivery under concurrency.
        builder.HasOne<Delivery>()
            .WithOne(delivery => delivery.Review)
            .HasForeignKey<Review>(review => review.DeliveryId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<Client>()
            .WithMany(client => client.Reviews)
            .HasForeignKey(review => review.ClientId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(review => review.ClientId);
    }
}
