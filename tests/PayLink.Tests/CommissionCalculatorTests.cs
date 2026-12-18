// Logical purpose: Unit tests for the agent commission amount (no database).
// Business purpose: Agent commission is 40% of the service fee, 0 when the fee is 0 (§2.6, D-4, US-12, US-14).

using System.Globalization;
using PayLink.Api.Modules.Fees.Application;

public class CommissionCalculatorTests
{
    [Theory]
    [InlineData("2.50", "0.40", "1.00")]
    [InlineData("3.00", "0.40", "1.20")]
    [InlineData("1.00", "0.40", "0.40")]
    [InlineData("0.00", "0.40", "0.00")]   // promotion: fee 0 gives commission 0
    public void Commission_is_a_share_of_the_fee(string fee, string rate, string expected)
    {
        var result = CommissionCalculator.Calculate(
            decimal.Parse(fee, CultureInfo.InvariantCulture),
            decimal.Parse(rate, CultureInfo.InvariantCulture));

        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), result);
    }
}