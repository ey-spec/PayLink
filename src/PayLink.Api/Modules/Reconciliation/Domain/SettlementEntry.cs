namespace PayLink.Api.Modules.Reconciliation.Domain;

public class SettlementEntry
{
    public Guid Id { get; private set; }
    public Guid FileId { get; private set; }
    public string Reference { get; private set; } = string.Empty;
    public decimal Amount { get; private set; }
    public string BillerStatus { get; private set; } = string.Empty;

    private SettlementEntry() { }

    public SettlementEntry(Guid fileId, string reference, decimal amount, string billerStatus)
    {
        Id = Guid.NewGuid();
        FileId = fileId;
        Reference = reference;
        Amount = amount;
        BillerStatus = billerStatus;
    }
}