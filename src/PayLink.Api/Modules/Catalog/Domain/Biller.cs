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
}