namespace PayLink.Api.Modules.Accounts.Domain;

// Append-only row (US-07). The two deltas are the D-22 design.
public class LedgerEntry
{
    public Guid Id { get; private set; }
    public Guid WalletId { get; private set; }
    public Guid? PaymentId { get; private set; } // null for top-ups
    public LedgerEntryType Type { get; private set; }
    public decimal AvailableDelta { get; private set; }
    public decimal HeldDelta { get; private set; }
    public DateTime CreatedAt { get; private set; }

    private LedgerEntry() { }

    public LedgerEntry(
        Guid walletId,
        Guid? paymentId,
        LedgerEntryType type,
        decimal availableDelta,
        decimal heldDelta)
    {
        Id = Guid.NewGuid();
        WalletId = walletId;
        PaymentId = paymentId;
        Type = type;
        AvailableDelta = availableDelta;
        HeldDelta = heldDelta;
        CreatedAt = DateTime.UtcNow;
    }
}