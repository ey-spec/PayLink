// Logical purpose: Calculates the agent commission from the service fee.
// Business purpose: Agent commission is 40% of the fee (§2.6). A promotion fee of 0 gives a commission of 0 (D-4, US-12).
//                   The rate is passed in from configuration (AgentCommissionRate), never hard-coded.

namespace PayLink.Api.Modules.Fees.Application;

public static class CommissionCalculator
{
    public static decimal Calculate(decimal fee, decimal rate) =>
        decimal.Round(fee * rate, 2, MidpointRounding.AwayFromZero);
}