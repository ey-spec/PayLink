// Logical purpose: OBSERVER pattern subscriber for payment outcome events.
// Business purpose: Replaces the temporary LoggingPaymentEventHandler. Dispatches SMS and Push notifications
//                   via NotificationDispatcher whenever a payment becomes Completed, Failed, or Unknown (FR-22, US-31).

using PayLink.Api.Modules.Notifications.Domain;
using PayLink.Api.Modules.Payments.Application.Events;

namespace PayLink.Api.Modules.Notifications.Application;

public sealed class PaymentNotificationHandler : IPaymentEventHandler
{
    private static readonly Channel[] DefaultChannels = [Channel.Sms, Channel.Push];

    private readonly INotificationStore _store;
    private readonly NotificationDispatcher _dispatcher;
    private readonly ILogger<PaymentNotificationHandler> _logger;

    public PaymentNotificationHandler(
        INotificationStore store,
        NotificationDispatcher dispatcher,
        ILogger<PaymentNotificationHandler> logger)
    {
        _store = store;
        _dispatcher = dispatcher;
        _logger = logger;
    }

    public async Task HandleAsync(PaymentEvent paymentEvent, CancellationToken cancellationToken)
    {
        var spec = NotificationTemplateRenderer.SpecFor(paymentEvent);
        if (spec is null)
        {
            return;
        }

        var context = await _store.LoadContextAsync(paymentEvent.PaymentId, paymentEvent.CustomerId, cancellationToken);
        if (context is null)
        {
            _logger.LogWarning(
                "Skipping notification for payment {PaymentId}: recipient {CustomerId} was not found.",
                paymentEvent.PaymentId, paymentEvent.CustomerId);
            return;
        }

        foreach (var channel in DefaultChannels)
        {
            try
            {
                await _dispatcher.DispatchAsync(paymentEvent, spec, context, channel, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                // One failing channel must not prevent the other channel from being attempted.
                _logger.LogError(ex,
                    "Failed to dispatch {Channel} notification for payment {PaymentId}.",
                    channel, paymentEvent.PaymentId);
            }
        }
    }
}
