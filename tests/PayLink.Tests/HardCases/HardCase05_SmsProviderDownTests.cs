// Logical purpose: Automated test for §2.7 Hard Case 5 (SMS provider is down when a payment completes).
// Business purpose: Proves FR-22, FR-23, US-32, D-27: the payment remains Completed and the SMS notification
//                   is retried 3 times (4 total attempts) before being marked Undelivered.

using Microsoft.Extensions.Logging.Abstractions;
using PayLink.Api.Modules.Notifications.Application;
using PayLink.Api.Modules.Notifications.Domain;
using PayLink.Api.Modules.Payments.Application.Events;
using PayLink.Api.Modules.Payments.Domain;

namespace PayLink.Tests.HardCases;

public class HardCase05_SmsProviderDownTests
{
    [Fact]
    public async Task Sms_provider_outage_retries_3_times_marks_undelivered_and_keeps_payment_completed()
    {
        var customerId = Guid.NewGuid();
        var payment = new Payment(customerId, null, Guid.NewGuid(), null, 350.00m, 2.50m);
        payment.TransitionTo(PaymentState.FundsHeld, "Held");
        payment.TransitionTo(PaymentState.SentToBiller, "Sent");
        payment.TransitionTo(PaymentState.Completed, "Confirmed");

        var store = new InMemoryNotificationStore();
        var smsAttempts = 0;
        var downSmsSender = new StubSender(Channel.Sms, () =>
        {
            smsAttempts++;
            throw new HttpRequestException("SMS gateway 503 Service Unavailable");
        });
        var workingPushSender = new StubSender(Channel.Push, () => true);

        var dispatcher = new NotificationDispatcher(
            store, [downSmsSender, workingPushSender], NullLogger<NotificationDispatcher>.Instance);
        var notificationHandler = new PaymentNotificationHandler(
            store, dispatcher, NullLogger<PaymentNotificationHandler>.Instance);

        var publisher = new InProcessPaymentEventPublisher(
            [notificationHandler], NullLogger<InProcessPaymentEventPublisher>.Instance);

        await publisher.PublishAsync(
            new PaymentCompleted(payment.Id, customerId, payment.Reference, payment.Amount, payment.Fee),
            CancellationToken.None);

        Assert.Equal(PaymentState.Completed, payment.State);
        Assert.Equal(4, smsAttempts); // 1 initial + 3 retries

        var smsNotification = Assert.Single(store.Notifications, n => n.Channel == Channel.Sms);
        Assert.Equal(NotificationStatus.Undelivered, smsNotification.Status);
        Assert.Equal(4, store.Attempts.Count(a => a.NotificationId == smsNotification.Id && !a.Success));
    }

    private sealed class InMemoryNotificationStore : INotificationStore
    {
        public List<Notification> Notifications { get; } = [];
        public List<NotificationAttempt> Attempts { get; } = [];

        public Task<NotificationDeliveryContext?> LoadContextAsync(Guid paymentId, Guid recipientId, CancellationToken cancellationToken) =>
            Task.FromResult<NotificationDeliveryContext?>(new NotificationDeliveryContext("01000000050", "ElectroCo"));

        public Task<NotificationTemplate> GetOrCreateTemplateAsync(string code, Channel channel, string defaultText, CancellationToken cancellationToken) =>
            Task.FromResult(new NotificationTemplate(code, channel, defaultText));

        public Task CreateNotificationAsync(Notification notification, CancellationToken cancellationToken)
        {
            Notifications.Add(notification);
            return Task.CompletedTask;
        }

        public Task RecordAttemptAndStatusAsync(Notification notification, NotificationAttempt attempt, CancellationToken cancellationToken)
        {
            Attempts.Add(attempt);
            return Task.CompletedTask;
        }
    }

    private sealed class StubSender : INotificationSender
    {
        private readonly Func<bool> _send;
        public StubSender(Channel channel, Func<bool> send) { Channel = channel; _send = send; }
        public Channel Channel { get; }
        public Task<bool> SendAsync(Guid recipientId, string recipientPhone, string body, CancellationToken cancellationToken) =>
            Task.FromResult(_send());
    }
}
