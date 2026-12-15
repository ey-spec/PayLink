namespace PayLink.Api.Modules.BillerIntegration.Domain;

public class BillerCall
{
    public Guid Id { get; private set; }
    public Guid PaymentId { get; private set; }
    public Guid BillerId { get; private set; }
    public int AttemptNo { get; private set; }
    public string? BillerReference { get; private set; }
    public BillerCallStatus Status { get; private set; }
    public string RawRequest { get; private set; } = string.Empty;
    public string? RawResponse { get; private set; } // null on timeout
    public DateTime At { get; private set; }

    private BillerCall() { }

    public BillerCall(Guid paymentId, Guid billerId, int attemptNo, BillerCallStatus status,
        string rawRequest, string? rawResponse, string? billerReference)
    {
        Id = Guid.NewGuid();
        PaymentId = paymentId;
        BillerId = billerId;
        AttemptNo = attemptNo;
        Status = status;
        RawRequest = rawRequest;
        RawResponse = rawResponse;
        BillerReference = billerReference;
        At = DateTime.UtcNow;
    }
}