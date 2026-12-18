// Logical purpose: Picks the right Strategy for a fee rule, applies the promotion, and rounds.
// Business purpose: The single place that answers "what fee does PayLink charge?" (FR-16, US-11, US-12).
//                   The payment step will reuse it later so both always agree.

using System.Text.Json;
using PayLink.Api.Modules.Fees.Domain;

namespace PayLink.Api.Modules.Fees.Application;

public sealed class FeeCalculator
{
    private readonly Dictionary<FeeRuleType, IFeeStrategy> _strategies;

    // DI hands us every registered IFeeStrategy, so adding a strategy needs no change here.
    public FeeCalculator(IEnumerable<IFeeStrategy> strategies)
    {
        _strategies = strategies.ToDictionary(s => s.Type);
    }

    public decimal Calculate(FeeRule rule, decimal amount, bool promotionActive)
    {
        // US-12: inside a promotion period the fee is 0 for that biller.
        if (promotionActive)
        {
            return 0.00m;
        }

        if (!_strategies.TryGetValue(rule.Type, out var strategy))
        {
            throw new InvalidOperationException($"No fee strategy registered for '{rule.Type}'.");
        }

        using var doc = JsonDocument.Parse(rule.Params);
        return decimal.Round(strategy.Calculate(amount, doc.RootElement), 2, MidpointRounding.AwayFromZero);
    }
}