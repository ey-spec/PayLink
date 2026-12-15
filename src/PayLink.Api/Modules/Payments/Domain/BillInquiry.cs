namespace PayLink.Api.Modules.Payments.Domain;

public class BillInquiry
{
    public Guid Id { get; private set; }
    public Guid BillerServiceId { get; private set; }
    public Guid AccountId { get; private set; }
    public string InputValues { get; private set; } = "{}"; // JSON, e.g. {"meter_number":"123"}
    public decimal BillAmount { get; private set; }
    public decimal Fee { get; private set; }
    public decimal Total { get; private set; }
    public DateTime ExpiresAt { get; private set; } // pending D-21

    private BillInquiry() { }

    public BillInquiry(Guid billerServiceId, Guid accountId, string inputValues,
        decimal billAmount, decimal fee, DateTime expiresAt)
    {
        Id = Guid.NewGuid();
        BillerServiceId = billerServiceId;
        AccountId = accountId;
        InputValues = inputValues;
        BillAmount = billAmount;
        Fee = fee;
        Total = billAmount + fee;
        ExpiresAt = expiresAt;
    }
}