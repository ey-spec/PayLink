namespace PayLink.Api.Modules.Accounts.Domain;

// No balance property on purpose: a balance is the sum of ledger entries (FR-5).
public class Wallet
{
    public Guid Id { get; private set; }
    public Guid AccountId { get; private set; }

    private Wallet() { }

    public Wallet(Guid accountId)
    {
        Id = Guid.NewGuid();
        AccountId = accountId;
    }
}