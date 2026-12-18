// Logical purpose: The five concrete rules of the chain (several small classes share one file).
// Business purpose: Blocked account, velocity, single-payment range, daily limit and disabled biller
//                   (FR-18, FR-19, FR-21, US-16, US-22, US-23, US-24).

using System.Globalization;
using PayLink.Api.Modules.Fraud.Domain;

namespace PayLink.Api.Modules.Payments.Application.Checks;

internal static class Money
{
    // Invariant culture so a reason never shows "5000,00" on a server with another locale.
    public static string F(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);
}

// Any active block on the customer (or the agent) stops the payment (D-10).
public sealed class AccountBlockedHandler : PaymentCheckHandler
{
    protected override PaymentCheckResult Check(PaymentCheckContext c) => c.ActiveBlock switch
    {
        null => PaymentCheckResult.Pass,
        BlockType.ManualSupport => PaymentCheckResult.Reject("Your account is blocked. Please contact support."),
        _ => PaymentCheckResult.Reject("Your account is temporarily blocked because of too many payments. Please try again in a few minutes.")
    };
}

// More than 5 payments in 60 seconds: the 6th is rejected and a 10-minute block is placed (§2.6, US-23).
public sealed class VelocityHandler : PaymentCheckHandler
{
    protected override PaymentCheckResult Check(PaymentCheckContext c) =>
        c.RecentPaymentCount >= c.VelocityMaxPayments
            ? PaymentCheckResult.Reject("Too many payments in a short time. Your account is blocked for 10 minutes.", placeVelocityBlock: true)
            : PaymentCheckResult.Pass;
}

// 5 to 10,000 EGP for every payment (§2.6), and the service's own range (FR-7).
public sealed class AmountRangeHandler : PaymentCheckHandler
{
    protected override PaymentCheckResult Check(PaymentCheckContext c)
    {
        if (c.Amount < c.SingleMin || c.Amount > c.SingleMax)
        {
            return PaymentCheckResult.Reject(
                $"The amount is outside the single-payment limit of {Money.F(c.SingleMin)} to {Money.F(c.SingleMax)} EGP.");
        }

        if (c.Amount < c.ServiceMin || c.Amount > c.ServiceMax)
        {
            return PaymentCheckResult.Reject(
                $"The amount is outside the allowed range for this service ({Money.F(c.ServiceMin)} to {Money.F(c.ServiceMax)} EGP).");
        }

        return PaymentCheckResult.Pass;
    }
}

// Bill amount only, never the fee (D-14). Exactly at the limit is allowed (US-22).
public sealed class DailyLimitHandler : PaymentCheckHandler
{
    protected override PaymentCheckResult Check(PaymentCheckContext c) =>
        c.DailyTotalSoFar + c.Amount > c.DailyLimit
            ? PaymentCheckResult.Reject($"The daily limit of {Money.F(c.DailyLimit)} EGP would be exceeded.")
            : PaymentCheckResult.Pass;
}

public sealed class BillerActiveHandler : PaymentCheckHandler
{
    protected override PaymentCheckResult Check(PaymentCheckContext c) =>
        c.BillerActive
            ? PaymentCheckResult.Pass
            : PaymentCheckResult.Reject("This biller or service is currently unavailable.");
}