namespace PayLink.Api.Modules.Fees.Domain;

public class Commission
{
    public Guid Id { get; private set; }
    public Guid PaymentId { get; private set; }
    public Guid AgentId { get; private set; }
    public decimal Amount { get; private set; }
    public DateTime CreditedAt { get; private set; }

    private Commission() { }

    public Commission(Guid paymentId, Guid agentId, decimal amount)
    {
        Id = Guid.NewGuid();
        PaymentId = paymentId;
        AgentId = agentId;
        Amount = amount;
        CreditedAt = DateTime.UtcNow;
    }
}