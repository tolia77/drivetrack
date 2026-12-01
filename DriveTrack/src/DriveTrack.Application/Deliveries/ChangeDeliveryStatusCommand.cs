using DriveTrack.Application.Common;
using DriveTrack.Domain.Deliveries;
using FluentValidation;

namespace DriveTrack.Application.Deliveries;

/// <param name="Status">Nullable so an omitted status is not bound to Pending.</param>
public sealed record ChangeDeliveryStatusCommand(DeliveryStatus? Status, string? Note);
