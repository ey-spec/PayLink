namespace PayLink.Api.Modules.Catalog.Domain;

public class BillerService
{
    public Guid Id { get; private set; }
    public Guid BillerId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public decimal MinAmount { get; private set; }
    public decimal MaxAmount { get; private set; }
    public bool Active { get; private set; }

    private BillerService() { }

    public BillerService(Guid billerId, string name, decimal minAmount, decimal maxAmount)
    {
        Id = Guid.NewGuid();
        BillerId = billerId;
        Name = name;
        MinAmount = minAmount;
        MaxAmount = maxAmount;
        Active = true;
    }

    // Updates service name and amount range; caller must validate minAmount <= maxAmount.
    public void Update(string name, decimal minAmount, decimal maxAmount)
    {
        Name = name;
        MinAmount = minAmount;
        MaxAmount = maxAmount;
    }

    // Enables or disables the service; returns true if the state actually changed.
    public bool SetActive(bool active)
    {
        if (Active == active)
        {
            return false;
        }

        Active = active;
        return true;
    }
}