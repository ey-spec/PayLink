// Logical purpose: Dispatches a notification for a single channel with up to 3 retries and full attempt logging.
// Business purpose: Implements US-31 & US-32 (§2.7 case 5): if a provider fails, retries 3 times
//                   (4 total attempts), records every NotificationAttempt, and marks Delivered or Undelivered
//                   without affecting the committed payment.

using PayLink.Api.Modules.Notifications.Domain;
using PayLink.Api.Modules.Payments.Application.Events;

namespace PayLink.Api.Modules.Notifications.Application;

public sealed record NotificationDeliveryContext(string RecipientPhone, string BillerName);

public interface INotificationStore
{
    Task<NotificationDeliveryContext?> LoadContextAsync(Guid paymentId, Guid recipientId, CancellationToken cancellationToken);
    Task<NotificationTemplate> GetOrCreateTemplateAsync(string code, Channel channel, string defaultText, CancellationToken cancellationToken);
    Task CreateNotificationAsync(Notification notification, CancellationToken cancellationToken);
    Task RecordAttemptAndStatusAsync(Notification notification, NotificationAttempt attempt, CancellationToken cancellationToken);
}

public sealed class NotificationDispatcher
{
    public const int MaxRetries = 3;
    public const int TotalMaxAttempts = 1 + MaxRetries;
    private const int MaxBodyLength = 1000;

    private readonly INotificationStore _store;
    private readonly IReadOnlyDictionary<Channel, INotificationSender> _senders;
    private readonly ILogger<NotificationDispatcher> _logger;

    public NotificationDispatcher(
        INotificationStore store,
        IEnumerable<INotificationSender> senders,
        ILogger<NotificationDispatcher> logger)
    {
        _store = store;
        _senders = senders.ToDictionary(s => s.Channel);
        _logger = logger;
    }

    public async Task DispatchAsync(
        PaymentEvent paymentEvent,
        NotificationTemplateSpec spec,
        NotificationDeliveryContext context,
        Channel channel,
        CancellationToken cancellationToken)
    {
        var template = await _store.GetOrCreateTemplateAsync(spec.Code, channel, spec.DefaultText, cancellationToken);
        var rendered = NotificationTemplateRenderer.Render(template.Text, paymentEvent, context.BillerName);
        if (rendered.Length > MaxBodyLength)
        {
            rendered = rendered[..MaxBodyLength];
        }

        var notification = new Notification(template.Id, paymentEvent.CustomerId, paymentEvent.PaymentId, channel, rendered);
        await _store.CreateNotificationAsync(notification, cancellationToken);

        _senders.TryGetValue(channel, out var sender);

        for (var attemptNo = 1; attemptNo <= TotalMaxAttempts; attemptNo++)
        {
            var succeeded = false;
            if (sender is not null)
            {
                try
                {
                    succeeded = await sender.SendAsync(
                        paymentEvent.CustomerId,
                        context.RecipientPhone,
                        rendered,
                        cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex,
                        "Notification {NotificationId} ({Channel}) attempt {AttemptNo} threw an exception.",
                        notification.Id, channel, attemptNo);
                }
            }
            else
            {
                _logger.LogWarning("No INotificationSender registered for channel {Channel}.", channel);
            }

            if (succeeded)
            {
                notification.MarkDelivered();
                await _store.RecordAttemptAndStatusAsync(
                    notification,
                    new NotificationAttempt(notification.Id, attemptNo, success: true),
                    cancellationToken);
                return;
            }

            if (attemptNo == TotalMaxAttempts)
            {
                notification.MarkUndelivered();
            }

            await _store.RecordAttemptAndStatusAsync(
                notification,
                new NotificationAttempt(notification.Id, attemptNo, success: false),
                cancellationToken);
        }
    }
}
