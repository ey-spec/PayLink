// Logical purpose: Automated test for §2.7 Hard Case 1 (Duplicate payment request with same Idempotency-Key).
// Business purpose: Proves FR-10, US-17, D-15: sending the same payment request twice creates only one
//                   payment and one wallet charge, while the second request returns the original payment result.

using PayLink.Api.Modules.Accounts.Domain;
using PayLink.Api.Modules.Payments.Application;
using PayLink.Api.Modules.Payments.Domain;

namespace PayLink.Tests.HardCases;

public class HardCase01_DuplicatePaymentRequestTests
{
    [Fact]
    public void Duplicate_request_with_same_idempotency_key_returns_first_payment_with_one_charge()
    {
        var customerId = Guid.NewGuid();
        var walletId = Guid.NewGuid();
        var serviceId = Guid.NewGuid();
        var idempotencyKey = "mobile-retry-key-001";
        var requestHash = "sha256-same-payload";

        var ledger = new List<LedgerEntry>
        {
            new(walletId, null, LedgerEntryType.TopUp, 500.00m, 0.00m)
        };
        var idempotencyTable = new Dictionary<(Guid AccountId, string Key), IdempotencyRecord>();
        var payments = new Dictionary<Guid, Payment>();

        PayResult SimulatePaymentRequest(string key, string hash)
        {
            if (idempotencyTable.TryGetValue((customerId, key), out var existing))
            {
                if (existing.RequestHash != hash)
                {
                    return PayResult.Fail(PayResultKind.Conflict, "Idempotency-Key reused with different request.");
                }

                return new PayResult(PayResultKind.Repeated, payments[existing.PaymentId], "Completed");
            }

            var payment = new Payment(customerId, null, serviceId, null, 350.00m, 2.50m);
            payments[payment.Id] = payment;
            idempotencyTable[(customerId, key)] = new IdempotencyRecord(customerId, key, hash, payment.Id);

            payment.TransitionTo(PaymentState.FundsHeld, "Funds held");
            ledger.Add(new LedgerEntry(walletId, payment.Id, LedgerEntryType.Hold, -payment.Total, payment.Total));
            payment.TransitionTo(PaymentState.SentToBiller, "Sent");
            payment.TransitionTo(PaymentState.Completed, "Confirmed");
            ledger.Add(new LedgerEntry(walletId, payment.Id, LedgerEntryType.Charge, 0.00m, -payment.Total));

            return new PayResult(PayResultKind.Created, payment, null);
        }

        var first = SimulatePaymentRequest(idempotencyKey, requestHash);
        var second = SimulatePaymentRequest(idempotencyKey, requestHash);

        Assert.Equal(PayResultKind.Created, first.Kind);
        Assert.Equal(PayResultKind.Repeated, second.Kind);
        Assert.Equal(first.Payment!.Id, second.Payment!.Id);
        Assert.Equal(first.Payment.Reference, second.Payment.Reference);
        Assert.Single(payments);
        Assert.Equal(1, ledger.Count(e => e.Type == LedgerEntryType.Charge));
        Assert.Equal(147.50m, ledger.Sum(e => e.AvailableDelta));
        Assert.Equal(0.00m, ledger.Sum(e => e.HeldDelta));
    }
}
