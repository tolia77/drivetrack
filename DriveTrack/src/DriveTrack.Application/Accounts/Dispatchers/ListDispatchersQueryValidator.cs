using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Application.Common.Paging;
using FluentValidation;

namespace DriveTrack.Application.Accounts.Dispatchers;

public sealed class ListDispatchersQueryValidator : AbstractValidator<ListDispatchersQuery>
{
    public const int MaximumLimit = 100;

    public ListDispatchersQueryValidator()
    {
        RuleFor(query => query.Offset)
            .GreaterThanOrEqualTo(0).WithMessage(nameof(ErrorCode.COMMON_PAGING_OFFSET_INVALID));

        RuleFor(query => query.Limit)
            .GreaterThan(0).WithMessage(nameof(ErrorCode.COMMON_PAGING_LIMIT_INVALID))
            .LessThanOrEqualTo(MaximumLimit)
                .WithMessage(nameof(ErrorCode.COMMON_PAGING_LIMIT_INVALID));

        RuleFor(query => query.Sort)
            .Must(ListSort.IsKnown<DispatcherSort>).WithMessage(nameof(ErrorCode.COMMON_SORT_INVALID));
    }
}
