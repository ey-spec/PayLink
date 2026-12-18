// Logical purpose: The query behind the daily limit: how much bill amount a customer has used today (Cairo day).
// Business purpose: Counts FundsHeld, SentToBiller, Unknown and Completed. Rejected, Failed and Refunded free the
//                   amount again. Fees and top-ups are not counted (D-12, D-13, D-14, D-17).
//                   It is served by the index on payments (customer_id, created_at) (NFR-2).

using Microsoft.EntityFrameworkCore;
using PayLink.Api.Infrastructure.Persistence;
using PayLink.Api.Infrastructure.Time;
using PayLink.Api.Modules.Payments.Domain;

namespace PayLink.Api.Modules.Payments.Application;

public static class PaymentLimitQueries
{
    // A List, not an array: EF translates List.Contains reliably.
    private static readonly List<PaymentState> Counted =
        [PaymentState.FundsHeld, PaymentState.SentToBiller, PaymentState.Unknown, PaymentState.Completed];

    public static async Task<decimal> GetDailyTotalAsync(
        PayLinkDbContext db, Guid customerId, DateTime utcNow, CancellationToken cancellationToken)
    {
        var (start, end) = CairoDay.BoundsUtc(utcNow);

        return await db.Set<Payment>()
            .AsNoTracking()
            .Where(p => p.CustomerId == customerId && p.CreatedAt >= start && p.CreatedAt < end && Counted.Contains(p.State))
            .SumAsync(p => (decimal?)p.Amount, cancellationToken) ?? 0.00m;
    }
}