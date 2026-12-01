using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Domain.Reviews;

namespace DriveTrack.Domain.Clients;

public sealed class Client
{
    public ClientId Id { get; set; }

    public required UserId UserId { get; set; }

    public required string PhoneNumber { get; set; }

    /// <summary>Survives the client's deletion with a null owner.</summary>
    public ICollection<Delivery> Deliveries { get; } = [];

    public ICollection<Review> Reviews { get; } = [];
}
