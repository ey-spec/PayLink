namespace PayLink.Api.Modules.Payments.Domain;

public class PaymentStateChange
{
    public Guid Id { get; private set; }
    public Guid PaymentId { get; private set; }
    public PaymentState FromState { get; private set; }
    public PaymentState ToState { get; private set; }
    public string Reason { get; private set; } = string.Empty;
    public DateTime At { get; private set; }

    private PaymentStateChange() { }

    public PaymentStateChange(Guid paymentId, PaymentState from, PaymentState to, string reason)
    {
        Id = Guid.NewGuid();
        PaymentId = paymentId;
        FromState = from;
        ToState = to;
        Reason = reason;
        At = DateTime.UtcNow;
    }
}