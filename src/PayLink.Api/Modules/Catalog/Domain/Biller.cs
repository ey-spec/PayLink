namespace PayLink.Api.Modules.Catalog.Domain;

public class Biller
{
    public Guid Id { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public BillerCategory Category { get; private set; }
    public bool Active { get; private set; }

    private Biller() { }

    public Biller(string code, string name, BillerCategory category)
    {
        Id = Guid.NewGuid();
        Code = code;
        Name = name;
        Category = category;
        Active = true;
    }

    // Updates biller details; applies to new payments (US-10).
    public void UpdateDetails(string code, string name, BillerCategory category)
    {
        Code = code;
        Name = name;
        Category = category;
    }

    // Enables or disables the biller; returns true if the state actually changed.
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