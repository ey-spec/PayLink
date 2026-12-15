namespace PayLink.Api.Modules.Reconciliation.Domain;

public class SettlementFile
{
    public Guid Id { get; private set; }
    public Guid BillerId { get; private set; }
    public DateOnly BusinessDate { get; private set; }
    public DateTime PeriodFrom { get; private set; }
    public DateTime PeriodTo { get; private set; }
    public string FileHash { get; private set; } = string.Empty;
    public string Status { get; private set; } = string.Empty;

    private SettlementFile() { }

    public SettlementFile(Guid billerId, DateOnly businessDate, DateTime periodFrom,
        DateTime periodTo, string fileHash, string status)
    {
        Id = Guid.NewGuid();
        BillerId = billerId;
        BusinessDate = businessDate;
        PeriodFrom = periodFrom;
        PeriodTo = periodTo;
        FileHash = fileHash;
        Status = status;
    }
}