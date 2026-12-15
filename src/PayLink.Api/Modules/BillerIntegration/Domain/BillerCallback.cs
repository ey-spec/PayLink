namespace PayLink.Api.Modules.BillerIntegration.Domain;

public class BillerCallback
{
    public Guid Id { get; private set; }
    public Guid? PaymentId { get; private set; } // null when the reference is unknown
    public string Reference { get; private set; } = string.Empty;
    public string Payload { get; private set; } = string.Empty;
    public CallbackOutcome Outcome { get; private set; }
    public DateTime ReceivedAt { get; private set; }

    private BillerCallback() { }

    public BillerCallback(Guid? paymentId, string reference, string payload, CallbackOutcome outcome)
    {
        Id = Guid.NewGuid();
        PaymentId = paymentId;
        Reference = reference;
        Payload = payload;
        Outcome = outcome;
        ReceivedAt = DateTime.UtcNow;
    }
}