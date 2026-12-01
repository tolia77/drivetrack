using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Application.Common.Paging;
using FluentValidation;

namespace DriveTrack.Application.Deliveries;

public sealed class ListDeliveriesQueryValidator : AbstractValidator<ListDeliveriesQuery>
{
    public const int MaximumLimit = 100;

    public ListDeliveriesQueryValidator()
    {
        RuleFor(query => query.Offset)
            .GreaterThanOrEqualTo(0).WithMessage(nameof(ErrorCode.COMMON_PAGING_OFFSET_INVALID));

        RuleFor(query => query.Limit)
            .GreaterThan(0).WithMessage(nameof(ErrorCode.COMMON_PAGING_LIMIT_INVALID))
            .LessThanOrEqualTo(MaximumLimit)
                .WithMessage(nameof(ErrorCode.COMMON_PAGING_LIMIT_INVALID));

        RuleFor(query => query.Sort)
            .Must(ListSort.IsKnown<DeliverySort>).WithMessage(nameof(ErrorCode.COMMON_SORT_INVALID));

        // The converter accepts a number for an enum, so `?status=42` arrives as an undefined member.
        RuleFor(query => query.Status)
            .IsInEnum().WithMessage(nameof(ErrorCode.DELIVERY_STATUS_UNKNOWN));
    }
}
