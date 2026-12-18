// Logical purpose: Builds the chain in ONE place, in the order the brief lists the checks.
// Business purpose: The order is a business decision (blocks, velocity, range, daily limit, disabled biller).
//                   Handlers keep no state, so a new chain per payment is cheap and thread safe.

namespace PayLink.Api.Modules.Payments.Application.Checks;

public static class PaymentCheckChain
{
    public static PaymentCheckHandler Build()
    {
        var first = new AccountBlockedHandler();
        first.SetNext(new VelocityHandler())
             .SetNext(new AmountRangeHandler())
             .SetNext(new DailyLimitHandler())
             .SetNext(new BillerActiveHandler());
        return first;
    }
}