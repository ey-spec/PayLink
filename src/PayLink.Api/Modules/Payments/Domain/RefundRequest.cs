namespace PayLink.Api.Modules.Payments.Domain;

public class RefundRequest
{
    public Guid Id { get; private set; }
    public Guid PaymentId { get; private set; }
    public Guid RequestedBy { get; private set; }
    public Guid? DecidedBy { get; private set; }
    public decimal Amount { get; private set; }
    public string Reason { get; private set; } = string.Empty;
    public RefundRequestStatus Status { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime? DecidedAt { get; private set; }

    private RefundRequest() { }

    public RefundRequest(Guid paymentId, Guid requestedBy, decimal amount, string reason)
    {
        Id = Guid.NewGuid();
        PaymentId = paymentId;
        RequestedBy = requestedBy;
        Amount = amount;
        Reason = reason;
        Status = RefundRequestStatus.Pending;
        CreatedAt = DateTime.UtcNow;
    }
}