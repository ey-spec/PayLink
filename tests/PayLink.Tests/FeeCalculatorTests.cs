// Logical purpose: Unit tests for the fee Strategy classes and the FeeCalculator (no database needed).
// Business purpose: Proves the fee rules of brief §2.6 (fixed, 1.5% with minimum, tiered, promotion = 0)
//                   with exact decimals (US-11, US-12, NFR-7).

using System.Globalization;
using PayLink.Api.Modules.Fees.Application;
using PayLink.Api.Modules.Fees.Domain;

public class FeeCalculatorTests
{
    private static FeeCalculator Create() => new(new IFeeStrategy[]
    {
        new FixedFeeStrategy(), new PercentageFeeStrategy(), new TieredFeeStrategy()
    });

    // Strings, not double: money never goes through floating point (NFR-7).
    [Theory]
    [InlineData(FeeRuleType.Fixed, "{\"fixed\":2.50}", "350.00", "2.50")]
    [InlineData(FeeRuleType.Percentage, "{\"rate\":0.015,\"min\":1.00}", "200.00", "3.00")]
    [InlineData(FeeRuleType.Percentage, "{\"rate\":0.015,\"min\":1.00}", "50.00", "1.00")]   // minimum applies
    [InlineData(FeeRuleType.Tiered, "{\"threshold\":200,\"low\":2.00,\"high\":4.00}", "200.00", "2.00")]
    [InlineData(FeeRuleType.Tiered, "{\"threshold\":200,\"low\":2.00,\"high\":4.00}", "200.01", "4.00")]
    public void Calculates_fee_by_rule(FeeRuleType type, string json, string amount, string expected)
    {
        var rule = new FeeRule(Guid.NewGuid(), type, json);

        var fee = Create().Calculate(rule, decimal.Parse(amount, CultureInfo.InvariantCulture), promotionActive: false);

        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), fee);
    }

    [Fact]
    public void Promotion_makes_the_fee_zero()
    {
        var rule = new FeeRule(Guid.NewGuid(), FeeRuleType.Fixed, "{\"fixed\":2.50}");

        Assert.Equal(0.00m, Create().Calculate(rule, 350.00m, promotionActive: true));
    }
}