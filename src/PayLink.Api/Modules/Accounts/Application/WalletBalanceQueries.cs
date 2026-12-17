// Logical purpose: Shared query helper for computing wallet balances from append-only ledger entries.
// Business purpose: Enforces FR-5 / US-07 by deriving available and held balances exclusively from the sum of
//                   ledger deltas rather than storing mutable balance columns.

using Microsoft.EntityFrameworkCore;
using PayLink.Api.Infrastructure.Persistence;

namespace PayLink.Api.Modules.Accounts.Application;

public static class WalletBalanceQueries
{
    // Sums AvailableDelta and HeldDelta for a wallet directly in PostgreSQL with 2-decimal precision.
    public static async Task<(decimal Available, decimal Held)> GetBalanceAsync(
        PayLinkDbContext db,
        Guid walletId,
        CancellationToken cancellationToken)
    {
        var totals = await db.Set<Domain.LedgerEntry>()
            .Where(e => e.WalletId == walletId)
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Available = g.Sum(e => e.AvailableDelta),
                Held = g.Sum(e => e.HeldDelta)
            })
            .FirstOrDefaultAsync(cancellationToken);

        return totals is null ? (0.00m, 0.00m) : (totals.Available, totals.Held);
    }
}
