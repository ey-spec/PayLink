namespace PayLink.Api.Modules.Payments.Domain;

// Decision D-18 & US-37: Completed is a final payment state, so a post-completion refund is modelled
// as a separate RefundRequest record (Pending -> Approved | Rejected) rather than mutating Payment.State.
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

    // Domain encapsulation: only a Pending request can be decided (US-37, paylink-api.md §6).
    public void Approve(Guid supportAccountId)
    {
        EnsurePending();
        Status = RefundRequestStatus.Approved;
        DecidedBy = supportAccountId;
        DecidedAt = DateTime.UtcNow;
    }

    public void Reject(Guid supportAccountId)
    {
        EnsurePending();
        Status = RefundRequestStatus.Rejected;
        DecidedBy = supportAccountId;
        DecidedAt = DateTime.UtcNow;
    }

    private void EnsurePending()
    {
        if (Status != RefundRequestStatus.Pending)
        {
            throw new InvalidOperationException($"Refund request '{Id}' is already {Status} and cannot be decided again.");
        }
    }
}