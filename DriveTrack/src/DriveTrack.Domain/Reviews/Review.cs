
using DriveTrack.Domain.Clients;

namespace DriveTrack.Domain.Reviews;

/// <summary>One review per delivery and rating 1-5 are database constraints, so races cannot bypass them.</summary>
public sealed class Review
{
    public int Id { get; set; }

    public int DeliveryId { get; set; }

    public ClientId ClientId { get; set; }

    public int Rating { get; set; }

    public required string Text { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
