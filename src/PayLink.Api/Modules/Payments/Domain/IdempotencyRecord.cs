namespace PayLink.Api.Modules.Payments.Domain;

public class IdempotencyRecord
{
    public Guid Id { get; private set; }
    public Guid AccountId { get; private set; }
    public string Key { get; private set; } = string.Empty;
    public string RequestHash { get; private set; } = string.Empty;
    public Guid PaymentId { get; private set; }
    public string? StoredResponse { get; private set; } // JSON, empty while the first request is in progress

    private IdempotencyRecord() { }

    public IdempotencyRecord(Guid accountId, string key, string requestHash, Guid paymentId)
    {
        Id = Guid.NewGuid();
        AccountId = accountId;
        Key = key;
        RequestHash = requestHash;
        PaymentId = paymentId;
    }
}