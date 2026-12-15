namespace PayLink.Api.Modules.Payments.Domain;

public class Payment
{
    public Guid Id { get; private set; }
    public Guid Reference { get; private set; }
    public Guid CustomerId { get; private set; }
    public Guid? AgentId { get; private set; }
    public Guid BillerServiceId { get; private set; }
    public Guid? InquiryId { get; private set; }
    public decimal Amount { get; private set; }
    public decimal Fee { get; private set; }
    public decimal Total { get; private set; }
    public PaymentState State { get; private set; }
    public DateTime CreatedAt { get; private set; }

    private Payment() { }

    public Payment(Guid customerId, Guid? agentId, Guid billerServiceId,
        Guid? inquiryId, decimal amount, decimal fee)
    {
        Id = Guid.NewGuid();
        Reference = Guid.NewGuid(); // D-3: created once, reused on every retry
        CustomerId = customerId;
        AgentId = agentId;
        BillerServiceId = billerServiceId;
        InquiryId = inquiryId;
        Amount = amount;
        Fee = fee;
        Total = amount + fee;
        State = PaymentState.Initiated;
        CreatedAt = DateTime.UtcNow;
    }
}