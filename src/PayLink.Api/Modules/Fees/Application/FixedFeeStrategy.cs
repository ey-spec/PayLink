// Logical purpose: Fixed fee, e.g. params {"fixed":2.50}.
// Business purpose: Electricity and water charge a flat 2.50 EGP (§2.6, US-11).

using System.Text.Json;
using PayLink.Api.Modules.Fees.Domain;

namespace PayLink.Api.Modules.Fees.Application;

public sealed class FixedFeeStrategy : IFeeStrategy
{
    public FeeRuleType Type => FeeRuleType.Fixed;

    public decimal Calculate(decimal amount, JsonElement parameters) =>
        parameters.GetProperty("fixed").GetDecimal();
}