// Logical purpose: Base class of the CHAIN OF RESPONSIBILITY. Each rule checks, then passes to the next rule.
// Business purpose: The first failing rule stops the chain and its reason goes to the customer (FR-18, FR-19).
//                   A new fraud rule = one new handler plus one line in PaymentCheckChain, no payment code changes.

namespace PayLink.Api.Modules.Payments.Application.Checks;

public abstract class PaymentCheckHandler
{
    private PaymentCheckHandler? _next;

    // Returns the NEXT handler so a chain can be written as a.SetNext(b).SetNext(c).
    public PaymentCheckHandler SetNext(PaymentCheckHandler next)
    {
        _next = next;
        return next;
    }

    public PaymentCheckResult Handle(PaymentCheckContext context)
    {
        var result = Check(context);
        if (!result.Passed)
        {
            return result;
        }

        return _next?.Handle(context) ?? PaymentCheckResult.Pass;
    }

    protected abstract PaymentCheckResult Check(PaymentCheckContext context);
}