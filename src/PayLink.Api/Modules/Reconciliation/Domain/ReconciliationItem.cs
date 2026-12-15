using PayLink.Api.Modules.Payments.Domain;

namespace PayLink.Api.Modules.Reconciliation.Domain;

public class ReconciliationItem
{
    public Guid Id { get; private set; }
    public Guid ReportId { get; private set; }
    public Guid? PaymentId { get; private set; } // null for MissingInPaylink
    public string Reference { get; private set; } = string.Empty;
    public DifferenceType Result { get; private set; }
    public decimal? PaylinkAmount { get; private set; }
    public decimal? FileAmount { get; private set; }
    public PaymentState? PaylinkState { get; private set; }
    public bool Reviewed { get; private set; }

    private ReconciliationItem() { }

    public ReconciliationItem(Guid reportId, Guid? paymentId, string reference, DifferenceType result,
        decimal? paylinkAmount, decimal? fileAmount, PaymentState? paylinkState)
    {
        Id = Guid.NewGuid();
        ReportId = reportId;
        PaymentId = paymentId;
        Reference = reference;
        Result = result;
        PaylinkAmount = paylinkAmount;
        FileAmount = fileAmount;
        PaylinkState = paylinkState;
        Reviewed = false;
    }
}