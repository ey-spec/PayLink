namespace PayLink.Api.Modules.Fees.Domain;

public class FeeRule
{
    public Guid Id { get; private set; }
    public Guid BillerServiceId { get; private set; }
    public FeeRuleType Type { get; private set; }
    public string Params { get; private set; } = "{}"; // JSON, e.g. {"fixed":2.50}

    private FeeRule() { }

    public FeeRule(Guid billerServiceId, FeeRuleType type, string paramsJson)
    {
        Id = Guid.NewGuid();
        BillerServiceId = billerServiceId;
        Type = type;
        Params = paramsJson;
    }

    // Replaces the rule type and JSON parameters for an existing service fee rule.
    public void Update(FeeRuleType type, string paramsJson)
    {
        Type = type;
        Params = paramsJson;
    }
}