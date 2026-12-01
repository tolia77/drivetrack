using DriveTrack.Domain.Common;
using DriveTrack.Domain.Deliveries;

namespace DriveTrack.Application.Tests.Deliveries;

public class DeliveryLifecycleTests
{
    [Fact]
    public void A_new_delivery_is_pending()
    {
        Assert.Equal(DeliveryStatus.Pending, New().Status);
    }

    [Theory]
    [InlineData(DeliveryStatus.Pending, new[] { DeliveryStatus.InTransit })]
    [InlineData(DeliveryStatus.InTransit, new[] { DeliveryStatus.Delivered, DeliveryStatus.Failed })]
    [InlineData(DeliveryStatus.Failed, new[] { DeliveryStatus.InTransit })]
    [InlineData(DeliveryStatus.Delivered, new DeliveryStatus[0])]
    public void The_lifecycle_leads_where_the_requirements_say_it_does(
        DeliveryStatus from,
        DeliveryStatus[] expected)
    {
        // Equality, not containment, so an undecided new transition fails here.
        Assert.Equal(expected, Delivery.NextStatuses(from));
    }

    [Fact]
    public void Every_status_has_a_declared_answer()
    {
        var statuses = Enum.GetValues<DeliveryStatus>();

        Assert.NotEmpty(statuses);

        foreach (var status in statuses)
        {
            Assert.NotNull(Delivery.NextStatuses(status));
        }
    }

    [Fact]
    public void A_status_outside_the_enum_is_refused_rather_than_read_as_a_dead_end()
    {
        // Guards against a `_ => []` default arm.
        Assert.Throws<ArgumentOutOfRangeException>(() => Delivery.NextStatuses((DeliveryStatus)42));
    }

    [Theory]
    [InlineData(DeliveryStatus.Pending, DeliveryStatus.InTransit)]
    [InlineData(DeliveryStatus.InTransit, DeliveryStatus.Delivered)]
    [InlineData(DeliveryStatus.InTransit, DeliveryStatus.Failed)]
    [InlineData(DeliveryStatus.Failed, DeliveryStatus.InTransit)]
    public void A_legal_move_is_made_and_reported_as_made(DeliveryStatus from, DeliveryStatus to)
    {
        var delivery = At(from);

        Assert.True(delivery.TryChangeStatus(to));
        Assert.Equal(to, delivery.Status);
    }

    [Theory]
    [InlineData(DeliveryStatus.Pending, DeliveryStatus.Delivered)]
    [InlineData(DeliveryStatus.Pending, DeliveryStatus.Failed)]
    [InlineData(DeliveryStatus.Failed, DeliveryStatus.Delivered)]
    [InlineData(DeliveryStatus.InTransit, DeliveryStatus.Pending)]
    [InlineData(DeliveryStatus.Delivered, DeliveryStatus.Pending)]
    [InlineData(DeliveryStatus.Delivered, DeliveryStatus.InTransit)]
    [InlineData(DeliveryStatus.Delivered, DeliveryStatus.Failed)]
    [InlineData(DeliveryStatus.Failed, DeliveryStatus.Pending)]
    // Same-status moves are refused: they would write a false timeline entry.
    [InlineData(DeliveryStatus.Pending, DeliveryStatus.Pending)]
    [InlineData(DeliveryStatus.InTransit, DeliveryStatus.InTransit)]
    [InlineData(DeliveryStatus.Delivered, DeliveryStatus.Delivered)]
    [InlineData(DeliveryStatus.Failed, DeliveryStatus.Failed)]
    public void An_illegal_move_is_refused_and_changes_nothing(DeliveryStatus from, DeliveryStatus to)
    {
        var delivery = At(from);

        Assert.False(delivery.TryChangeStatus(to));

        Assert.Equal(from, delivery.Status);
    }

    [Theory]
    [InlineData(DeliveryStatus.Pending)]
    [InlineData(DeliveryStatus.InTransit)]
    [InlineData(DeliveryStatus.Delivered)]
    [InlineData(DeliveryStatus.Failed)]
    public void Delivered_is_terminal_whatever_is_asked_of_it(DeliveryStatus requested)
    {
        var delivered = At(DeliveryStatus.Delivered);

        Assert.False(delivered.TryChangeStatus(requested));
        Assert.Equal(DeliveryStatus.Delivered, delivered.Status);
    }

    [Fact]
    public void A_failed_delivery_goes_back_on_the_road_and_can_then_be_delivered()
    {
        var delivery = At(DeliveryStatus.Failed);

        Assert.True(delivery.TryChangeStatus(DeliveryStatus.InTransit));
        Assert.True(delivery.TryChangeStatus(DeliveryStatus.Delivered));
        Assert.Equal(DeliveryStatus.Delivered, delivery.Status);
    }

    private static Delivery New() =>
        new()
        {
            PickupLocation = new Location(50.4501, 30.5234, null, null),
            DropoffLocation = new Location(49.8397, 24.0297, null, null),
            PackageDetails = "Одна палета",
            PackageWeightKg = 12.5m,
            CreatedAt = new DateTimeOffset(2026, 9, 7, 12, 0, 0, TimeSpan.Zero),
        };

    // No back door: a fixture that fabricated an unreachable state would test one.
    private static Delivery At(DeliveryStatus status)
    {
        var delivery = New();

        if (status != DeliveryStatus.Pending)
        {
            Assert.True(delivery.TryChangeStatus(DeliveryStatus.InTransit));
        }

        if (status is DeliveryStatus.Delivered or DeliveryStatus.Failed)
        {
            Assert.True(delivery.TryChangeStatus(status));
        }

        Assert.Equal(status, delivery.Status);

        return delivery;
    }
}
