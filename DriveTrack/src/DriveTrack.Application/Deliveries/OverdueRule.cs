using System.Linq.Expressions;
using DriveTrack.Domain.Deliveries;

namespace DriveTrack.Application.Deliveries;

// An expression so the in-memory check and the SQL count share one rule.
public static class OverdueRule
{
    private static readonly Expression<Func<Delivery, DateTimeOffset, bool>> Rule =
        (delivery, now) => delivery.WindowLatestAt != null
            && delivery.WindowLatestAt < now
            && (delivery.Status == DeliveryStatus.Pending || delivery.Status == DeliveryStatus.InTransit);

    private static readonly Func<Delivery, DateTimeOffset, bool> Compiled = Rule.Compile();

    public static bool IsOverdue(Delivery delivery, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(delivery);

        return Compiled(delivery, now);
    }

    // The instant is a captured member, not a constant, so EF Core emits a parameter instead of inlining it.
    public static Expression<Func<Delivery, bool>> At(DateTimeOffset now)
    {
        var instant = new Instant(now);

        var bound = new ReplaceParameter(
                Rule.Parameters[1],
                Expression.Property(Expression.Constant(instant), nameof(Instant.Value)))
            .Visit(Rule.Body);

        return Expression.Lambda<Func<Delivery, bool>>(bound, Rule.Parameters[0]);
    }

    private sealed record Instant(DateTimeOffset Value);

    private sealed class ReplaceParameter(ParameterExpression from, Expression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) =>
            node == from ? to : base.VisitParameter(node);
    }
}
