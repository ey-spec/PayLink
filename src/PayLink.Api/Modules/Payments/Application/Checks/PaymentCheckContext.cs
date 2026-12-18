// Logical purpose: The data every check rule reads, and the result a rule returns.
// Business purpose: The service loads these numbers once, so the rules are plain code that unit tests can run
//                   without a database. The real concurrency guard is the second daily-limit check inside the
//                   hold transaction (D-12, §2.7 case 4).

using PayLink.Api.Modules.Fraud.Domain;

namespace PayLink.Api.Modules.Payments.Application.Checks;

public sealed record PaymentCheckContext(
    decimal Amount,
    BlockType? ActiveBlock,
    int RecentPaymentCount,
    int VelocityMaxPayments,
    decimal SingleMin,
    decimal SingleMax,
    decimal ServiceMin,
    decimal ServiceMax,
    decimal DailyTotalSoFar,
    decimal DailyLimit,
    bool BillerActive);

public sealed record PaymentCheckResult(bool Passed, string? Reason, bool PlaceVelocityBlock)
{
    public static readonly PaymentCheckResult Pass = new(true, null, false);

    public static PaymentCheckResult Reject(string reason, bool placeVelocityBlock = false) =>
        new(false, reason, placeVelocityBlock);
}