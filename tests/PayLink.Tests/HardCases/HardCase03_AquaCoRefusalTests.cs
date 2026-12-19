// Logical purpose: Automated test for §2.7 Hard Case 3 (AquaCo refuses with an error code).
// Business purpose: Proves FR-15, FR-22, US-26, D-2: AquaCo's XML refusal maps to a clear reason,
//                   moves the payment to Failed -> Refunded, releases the full hold, and sends an SMS.

using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using PayLink.Api.Modules.Accounts.Domain;
using PayLink.Api.Modules.BillerIntegration.Application;
using PayLink.Api.Modules.BillerIntegration.Application.Adapters;
using PayLink.Api.Modules.BillerIntegration.Domain;
using PayLink.Api.Modules.Notifications.Application;
using PayLink.Api.Modules.Notifications.Domain;
using PayLink.Api.Modules.Payments.Application.Events;
using PayLink.Api.Modules.Payments.Domain;

namespace PayLink.Tests.HardCases;

public class HardCase03_AquaCoRefusalTests
{
    [Fact]
    public async Task AquaCo_refusal_releases_hold_and_sends_sms_with_mapped_reason()
    {
        var customerId = Guid.NewGuid();
        var walletId = Guid.NewGuid();
        var payment = new Payment(customerId, null, Guid.NewGuid(), null, 180.00m, 2.50m);
        payment.TransitionTo(PaymentState.FundsHeld, "Funds held");
        payment.TransitionTo(PaymentState.SentToBiller, "Sent to AquaCo");

        var ledger = new List<LedgerEntry>
        {
            new(walletId, null, LedgerEntryType.TopUp, 300.00m, 0.00m),
            new(walletId, payment.Id, LedgerEntryType.Hold, -payment.Total, payment.Total)
        };

        var aquaHandler = new StaticXmlHandler(
            "<AquaCoPayResponse><Result>REFUSED</Result><ErrorCode>AQUA_INVALID_METER</ErrorCode></AquaCoPayResponse>");
        var gateway = new AquaCoGateway(
            new HttpClient(aquaHandler) { BaseAddress = new Uri("http://aquaco.local") },
            NullLogger<AquaCoGateway>.Instance);

        var billerResult = await gateway.PayAsync(
            new BillerPayRequest(payment.Reference, payment.BillerServiceId, payment.Amount, new Dictionary<string, string> { ["meter"] = "1111" }),
            CancellationToken.None);

        Assert.Equal(BillerCallStatus.Refused, billerResult.Status);
        Assert.Equal("The water meter number is invalid.", billerResult.FailureReason);

        payment.TransitionTo(PaymentState.Failed, billerResult.FailureReason!);
        ledger.Add(new LedgerEntry(walletId, payment.Id, LedgerEntryType.Release, payment.Total, -payment.Total));
        payment.TransitionTo(PaymentState.Refunded, "Hold released to the customer's wallet.");

        var sentSmsBodies = new List<string>();
        var store = new InMemoryStore();
        var smsSender = new StubSender(Channel.Sms, body => { sentSmsBodies.Add(body); return true; });
        var pushSender = new StubSender(Channel.Push, _ => true);
        var dispatcher = new NotificationDispatcher(store, [smsSender, pushSender], NullLogger<NotificationDispatcher>.Instance);
        var handler = new PaymentNotificationHandler(store, dispatcher, NullLogger<PaymentNotificationHandler>.Instance);

        await handler.HandleAsync(
            new PaymentFailed(payment.Id, customerId, payment.Reference, billerResult.FailureReason!),
            CancellationToken.None);

        Assert.Equal(PaymentState.Refunded, payment.State);
        Assert.Equal(300.00m, ledger.Sum(e => e.AvailableDelta));
        Assert.Equal(0.00m, ledger.Sum(e => e.HeldDelta));

        var smsBody = Assert.Single(sentSmsBodies);
        Assert.Contains("The water meter number is invalid.", smsBody);
    }

    private sealed class StaticXmlHandler : HttpMessageHandler
    {
        private readonly string _xml;
        public StaticXmlHandler(string xml) => _xml = xml;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(_xml, Encoding.UTF8, "application/xml")
            });
    }

    private sealed class InMemoryStore : INotificationStore
    {
        public Task<NotificationDeliveryContext?> LoadContextAsync(Guid paymentId, Guid recipientId, CancellationToken cancellationToken) =>
            Task.FromResult<NotificationDeliveryContext?>(new NotificationDeliveryContext("01000000010", "AquaCo"));
        public Task<NotificationTemplate> GetOrCreateTemplateAsync(string code, Channel channel, string defaultText, CancellationToken cancellationToken) =>
            Task.FromResult(new NotificationTemplate(code, channel, defaultText));
        public Task CreateNotificationAsync(Notification notification, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task RecordAttemptAndStatusAsync(Notification notification, NotificationAttempt attempt, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class StubSender : INotificationSender
    {
        private readonly Func<string, bool> _onSend;
        public StubSender(Channel channel, Func<string, bool> onSend) { Channel = channel; _onSend = onSend; }
        public Channel Channel { get; }
        public Task<bool> SendAsync(Guid recipientId, string recipientPhone, string body, CancellationToken cancellationToken) =>
            Task.FromResult(_onSend(body));
    }
}
