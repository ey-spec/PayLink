// Logical purpose: The one helper that writes a ledger entry TOGETHER with its audit record.
// Business purpose: Every money movement has who, when and why (FR-25, US-36, NFR-5). Writing both in one place
//                   means nobody can add a ledger entry and forget the audit row. Nothing is saved here:
//                   the caller saves, so both land in the same transaction.

using System.Globalization;
using PayLink.Api.Infrastructure.Persistence;
using PayLink.Api.Modules.Accounts.Domain;
using PayLink.Api.Modules.Audit.Domain;

namespace PayLink.Api.Modules.Payments.Application;

public static class PaymentLedger
{
    public static void Add(
        PayLinkDbContext db,
        Guid actorId,
        Guid walletId,
        Guid paymentId,
        LedgerEntryType type,
        decimal availableDelta,
        decimal heldDelta,
        string reason)
    {
        var entry = new LedgerEntry(walletId, paymentId, type, availableDelta, heldDelta);
        var summary = string.Create(CultureInfo.InvariantCulture, $"available:{availableDelta:F2} held:{heldDelta:F2}");

        db.Add(entry);
        db.Add(new AuditRecord(actorId, $"Ledger{type}", nameof(LedgerEntry), entry.Id, null, summary, reason));
    }
}