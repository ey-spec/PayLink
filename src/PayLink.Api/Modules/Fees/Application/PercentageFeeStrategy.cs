// Logical purpose: Percentage fee with an optional minimum, e.g. params {"rate":0.015,"min":1.00}.
// Business purpose: Mobile top-up costs 1.5% of the amount, minimum 1 EGP (§2.6, US-11).

using System.Text.Json;
using PayLink.Api.Modules.Fees.Domain;

namespace PayLink.Api.Modules.Fees.Application;

public sealed class PercentageFeeStrategy : IFeeStrategy
{
    public FeeRuleType Type => FeeRuleType.Percentage;

    public decimal Calculate(decimal amount, JsonElement parameters)
    {
        var rate = parameters.GetProperty("rate").GetDecimal();
        var fee = decimal.Round(amount * rate, 2, MidpointRounding.AwayFromZero);

        // "min" is optional, so a rule like {"rate":0.02} also works.
        if (parameters.TryGetProperty("min", out var min))
        {
            fee = Math.Max(fee, min.GetDecimal());
        }

        return fee;
    }
}