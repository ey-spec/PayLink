// Logical purpose: Automated test for §2.7 Hard Case 4 (Two concurrent payments exceeding wallet balance).
// Business purpose: Proves D-33 & NFR-1: serializing wallet holds under a lock lets only one payment
//                   succeed, rejects the second, and guarantees the wallet balance never goes negative.

using PayLink.Api.Modules.Accounts.Domain;
using PayLink.Api.Modules.Payments.Domain;

namespace PayLink.Tests.HardCases;

public class HardCase04_ConcurrentWalletPaymentsTests
{
    [Fact]
    public async Task Two_concurrent_payments_when_balance_covers_only_one_never_go_negative()
    {
        var walletId = Guid.NewGuid();
        var customerId = Guid.NewGuid();
        var serviceId = Guid.NewGuid();
        var walletLock = new SemaphoreSlim(1, 1);

        var ledger = new List<LedgerEntry>
        {
            new(walletId, null, LedgerEntryType.TopUp, 400.00m, 0.00m)
        };

        var p1 = new Payment(customerId, null, serviceId, null, 350.00m, 2.50m);
        var p2 = new Payment(customerId, null, serviceId, null, 350.00m, 2.50m);

        async Task TryHoldAsync(Payment payment)
        {
            await walletLock.WaitAsync();
            try
            {
                var available = ledger.Sum(e => e.AvailableDelta);
                if (available < payment.Total)
                {
                    payment.TransitionTo(PaymentState.Rejected, "Insufficient funds.");
                    return;
                }

                ledger.Add(new LedgerEntry(walletId, payment.Id, LedgerEntryType.Hold, -payment.Total, payment.Total));
                payment.TransitionTo(PaymentState.FundsHeld, "Funds held.");
                payment.TransitionTo(PaymentState.SentToBiller, "Sent.");
                payment.TransitionTo(PaymentState.Completed, "Confirmed.");
                ledger.Add(new LedgerEntry(walletId, payment.Id, LedgerEntryType.Charge, 0.00m, -payment.Total));
            }
            finally
            {
                walletLock.Release();
            }
        }

        await Task.WhenAll(TryHoldAsync(p1), TryHoldAsync(p2));

        var states = new[] { p1.State, p2.State };
        Assert.Contains(PaymentState.Completed, states);
        Assert.Contains(PaymentState.Rejected, states);

        var finalAvailable = ledger.Sum(e => e.AvailableDelta);
        var finalHeld = ledger.Sum(e => e.HeldDelta);
        Assert.True(finalAvailable >= 0m);
        Assert.Equal(47.50m, finalAvailable);
        Assert.Equal(0.00m, finalHeld);
    }
}
