// Logical purpose: Two-tier fee, e.g. params {"threshold":200,"low":2.00,"high":4.00}.
// Business purpose: Internet pays 2 EGP up to 200 EGP and 4 EGP above (§2.6, US-11).

using System.Text.Json;
using PayLink.Api.Modules.Fees.Domain;

namespace PayLink.Api.Modules.Fees.Application;

public sealed class TieredFeeStrategy : IFeeStrategy
{
    public FeeRuleType Type => FeeRuleType.Tiered;

    public decimal Calculate(decimal amount, JsonElement parameters)
    {
        var threshold = parameters.GetProperty("threshold").GetDecimal();

        // Exactly 200.00 is still the low tier ("up to 200"); 200.01 is the high tier.
        return amount <= threshold
            ? parameters.GetProperty("low").GetDecimal()
            : parameters.GetProperty("high").GetDecimal();
    }
}