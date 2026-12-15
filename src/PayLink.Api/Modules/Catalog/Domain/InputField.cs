namespace PayLink.Api.Modules.Catalog.Domain;

public class InputField
{
    public Guid Id { get; private set; }
    public Guid BillerServiceId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public string Label { get; private set; } = string.Empty;
    public string ValidationPattern { get; private set; } = string.Empty;

    private InputField() { }

    public InputField(Guid billerServiceId, string name, string label, string validationPattern)
    {
        Id = Guid.NewGuid();
        BillerServiceId = billerServiceId;
        Name = name;
        Label = label;
        ValidationPattern = validationPattern;
    }
}