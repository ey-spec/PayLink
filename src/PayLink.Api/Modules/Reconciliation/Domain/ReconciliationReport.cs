namespace PayLink.Api.Modules.Reconciliation.Domain;

public class ReconciliationReport
{
    public Guid Id { get; private set; }
    public Guid FileId { get; private set; }
    public DateOnly BusinessDate { get; private set; }
    public DateTime CreatedAt { get; private set; }

    private ReconciliationReport() { }

    public ReconciliationReport(Guid fileId, DateOnly businessDate)
    {
        Id = Guid.NewGuid();
        FileId = fileId;
        BusinessDate = businessDate;
        CreatedAt = DateTime.UtcNow;
    }
}