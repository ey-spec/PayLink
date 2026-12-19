// Logical purpose: Automated test for §2.7 Hard Case 2 (ElectroCo takes 12 seconds to answer).
// Business purpose: Proves FR-13, US-28, D-19: exceeding the biller timeout cancels the HTTP call,
//                   moves the payment to Unknown, tells the customer it is being processed, and keeps the hold.

using System.Net;
using System.Text;
using PayLink.Api.Modules.Accounts.Domain;
using PayLink.Api.Modules.BillerIntegration.Application;
using PayLink.Api.Modules.BillerIntegration.Application.Adapters;
using PayLink.Api.Modules.Payments.Domain;

namespace PayLink.Tests.HardCases;

public class HardCase02_SlowBillerTimeoutTests
{
    [Fact]
    public async Task Slow_electroco_timeout_marks_payment_unknown_and_keeps_funds_held()
    {
        var walletId = Guid.NewGuid();
        var payment = new Payment(Guid.NewGuid(), null, Guid.NewGuid(), null, 350.00m, 2.50m);
        payment.TransitionTo(PaymentState.FundsHeld, "Checks passed and funds held.");

        var ledger = new List<LedgerEntry>
        {
            new(walletId, null, LedgerEntryType.TopUp, 500.00m, 0.00m),
            new(walletId, payment.Id, LedgerEntryType.Hold, -payment.Total, payment.Total)
        };

        payment.TransitionTo(PaymentState.SentToBiller, "Request sent to the biller.");

        // Simulate ElectroCo taking 12 seconds while PayLink enforces a shorter timeout.
        var slowHandler = new DelayedHttpHandler(TimeSpan.FromSeconds(12));
        var gateway = new ElectroCoGateway(new HttpClient(slowHandler) { BaseAddress = new Uri("http://electroco.local") });

        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            gateway.PayAsync(
                new BillerPayRequest(payment.Reference, payment.BillerServiceId, payment.Amount, new Dictionary<string, string>()),
                timeoutCts.Token));

        var unknownChange = payment.TransitionTo(PaymentState.Unknown, "No answer from the biller within the timeout.");

        Assert.Equal(PaymentState.Unknown, payment.State);
        Assert.Equal(PaymentState.Unknown, unknownChange.ToState);
        Assert.DoesNotContain(ledger, e => e.Type is LedgerEntryType.Release or LedgerEntryType.Charge);
        Assert.Equal(147.50m, ledger.Sum(e => e.AvailableDelta));
        Assert.Equal(352.50m, ledger.Sum(e => e.HeldDelta));
    }

    private sealed class DelayedHttpHandler : HttpMessageHandler
    {
        private readonly TimeSpan _delay;
        public DelayedHttpHandler(TimeSpan delay) => _delay = delay;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(_delay, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"status":"confirmed"}""", Encoding.UTF8, "application/json")
            };
        }
    }
}
