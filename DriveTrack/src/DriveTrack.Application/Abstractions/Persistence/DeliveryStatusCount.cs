using DriveTrack.Application.Authorization;
using DriveTrack.Application.Common;
using DriveTrack.Application.Deliveries;
using DriveTrack.Domain.Deliveries;

namespace DriveTrack.Application.Abstractions.Persistence;

public sealed record DeliveryStatusCount(DeliveryStatus Status, int Count);
