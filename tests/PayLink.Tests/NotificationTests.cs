// Logical purpose: Unit tests for Notifications (Observer subscriber, Adapter senders, template rendering, 3-retry logic).
// Business purpose: Proves US-31 & US-32 (§2.7 case 5): templates render outcome details, SMS and Push are
//                   dispatched, failures retry 3 times (4 attempts total), and Delivered/Undelivered are persisted.

using Microsoft.Extensions.Logging.Abstractions;
using PayLink.Api.Modules.Notifications.Application;
using PayLink.Api.Modules.Notifications.Domain;
using PayLink.Api.Modules.Payments.Application.Events;

public class NotificationTests
{
    [Fact]
    public void Template_renderer_fills_placeholders_for_completed_failed_and_unknown()
    {
        var reference = Guid.NewGuid();
        var completed = new PaymentCompleted(Guid.NewGuid(), Guid.NewGuid(), reference, 350.00m, 2.50m);
        var failed = new PaymentFailed(Guid.NewGuid(), Guid.NewGuid(), reference, "Invalid meter");
        var unknown = new PaymentUnknown(Guid.NewGuid(), Guid.NewGuid(), reference);

        var completedText = NotificationTemplateRenderer.Render(
            NotificationTemplateRenderer.SpecFor(completed)!.DefaultText, completed, "ElectroCo");
        var failedText = NotificationTemplateRenderer.Render(
            NotificationTemplateRenderer.SpecFor(failed)!.DefaultText, failed, "AquaCo");
        var unknownText = NotificationTemplateRenderer.Render(
            NotificationTemplateRenderer.SpecFor(unknown)!.DefaultText, unknown, "ElectroCo");

        Assert.Contains("ElectroCo", completedText);
        Assert.Contains("350.00", completedText);
        Assert.Contains("2.50", completedText);
        Assert.Contains(reference.ToString(), completedText);

        Assert.Contains("AquaCo", failedText);
        Assert.Contains("Invalid meter", failedText);

        Assert.Contains("being processed", unknownText);
    }

    [Fact]
    public async Task Dispatcher_retries_up_to_3_times_and_stops_when_a_retry_succeeds()
    {
        var store = new InMemoryNotificationStore();
        var attemptsBeforeSuccess = 0;
        var smsSender = new StubNotificationSender(Channel.Sms, (_, _, _, _) =>
        {
            attemptsBeforeSuccess++;
            return Task.FromResult(attemptsBeforeSuccess == 3);
        });

        var dispatcher = new NotificationDispatcher(store, [smsSender], NullLogger<NotificationDispatcher>.Instance);
        var evt = new PaymentCompleted(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 100.00m, 1.50m);

        await dispatcher.DispatchAsync(
            evt,
            NotificationTemplateRenderer.SpecFor(evt)!,
            new NotificationDeliveryContext("01000000001", "ElectroCo"),
            Channel.Sms,
            CancellationToken.None);

        var notification = Assert.Single(store.Notifications);
        Assert.Equal(NotificationStatus.Delivered, notification.Status);
        Assert.Equal(3, store.Attempts.Count);
        Assert.Equal([false, false, true], store.Attempts.Select(a => a.Success).ToArray());
        Assert.Equal([1, 2, 3], store.Attempts.Select(a => a.AttemptNo).ToArray());
    }

    [Fact]
    public async Task Dispatcher_marks_undelivered_after_initial_attempt_plus_3_failed_retries()
    {
        var store = new InMemoryNotificationStore();
        var smsSender = new StubNotificationSender(Channel.Sms, (_, _, _, _) =>
            throw new HttpRequestException("SMS provider down"));

        var dispatcher = new NotificationDispatcher(store, [smsSender], NullLogger<NotificationDispatcher>.Instance);
        var evt = new PaymentFailed(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Refused");

        await dispatcher.DispatchAsync(
            evt,
            NotificationTemplateRenderer.SpecFor(evt)!,
            new NotificationDeliveryContext("01000000002", "AquaCo"),
            Channel.Sms,
            CancellationToken.None);

        var notification = Assert.Single(store.Notifications);
        Assert.Equal(NotificationStatus.Undelivered, notification.Status);
        Assert.Equal(4, store.Attempts.Count);
        Assert.All(store.Attempts, a => Assert.False(a.Success));
        Assert.Equal([1, 2, 3, 4], store.Attempts.Select(a => a.AttemptNo).ToArray());
    }

    [Fact]
    public async Task Handler_sends_both_sms_and_push_and_sms_failure_does_not_block_push()
    {
        var store = new InMemoryNotificationStore();
        var smsSender = new StubNotificationSender(Channel.Sms, (_, _, _, _) => Task.FromResult(false));
        var pushSender = new StubNotificationSender(Channel.Push, (_, _, _, _) => Task.FromResult(true));

        var dispatcher = new NotificationDispatcher(store, [smsSender, pushSender], NullLogger<NotificationDispatcher>.Instance);
        var handler = new PaymentNotificationHandler(store, dispatcher, NullLogger<PaymentNotificationHandler>.Instance);

        var evt = new PaymentCompleted(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 200.00m, 2.00m);
        await handler.HandleAsync(evt, CancellationToken.None);

        Assert.Equal(2, store.Notifications.Count);
        var sms = Assert.Single(store.Notifications, n => n.Channel == Channel.Sms);
        var push = Assert.Single(store.Notifications, n => n.Channel == Channel.Push);
        Assert.Equal(NotificationStatus.Undelivered, sms.Status);
        Assert.Equal(NotificationStatus.Delivered, push.Status);
    }

    private sealed class InMemoryNotificationStore : INotificationStore
    {
        public List<Notification> Notifications { get; } = [];
        public List<NotificationAttempt> Attempts { get; } = [];

        public Task<NotificationDeliveryContext?> LoadContextAsync(Guid paymentId, Guid recipientId, CancellationToken cancellationToken) =>
            Task.FromResult<NotificationDeliveryContext?>(new NotificationDeliveryContext("01000000099", "ElectroCo"));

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

    private sealed class StubNotificationSender : INotificationSender
    {
        private readonly Func<Guid, string, string, CancellationToken, Task<bool>> _send;

        public StubNotificationSender(Channel channel, Func<Guid, string, string, CancellationToken, Task<bool>> send)
        {
            Channel = channel;
            _send = send;
        }

        public Channel Channel { get; }

        public Task<bool> SendAsync(Guid recipientId, string recipientPhone, string body, CancellationToken cancellationToken) =>
            _send(recipientId, recipientPhone, body, cancellationToken);
    }
}
