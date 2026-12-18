// Logical purpose: The OBSERVER pattern. Payment events, the subscriber interface, and an in-process publisher.
//                  (Several small types share one file.)
// Business purpose: Payment Processing announces "completed / failed / unknown" and never references SMS or push.
//                   If a subscriber breaks, the payment is NOT affected (§2.7 case 5, FR-22).
//                   Notifications will subscribe later. In Phase 2 this publisher is swapped for a message broker.

namespace PayLink.Api.Modules.Payments.Application.Events;

public abstract record PaymentEvent(Guid PaymentId, Guid CustomerId, Guid Reference);

public sealed record PaymentCompleted(Guid PaymentId, Guid CustomerId, Guid Reference, decimal Amount, decimal Fee)
    : PaymentEvent(PaymentId, CustomerId, Reference);

public sealed record PaymentFailed(Guid PaymentId, Guid CustomerId, Guid Reference, string Reason)
    : PaymentEvent(PaymentId, CustomerId, Reference);

public sealed record PaymentUnknown(Guid PaymentId, Guid CustomerId, Guid Reference)
    : PaymentEvent(PaymentId, CustomerId, Reference);

// A subscriber (observer). The Notifications module will implement this.
public interface IPaymentEventHandler
{
    Task HandleAsync(PaymentEvent paymentEvent, CancellationToken cancellationToken);
}

public interface IPaymentEventPublisher
{
    Task PublishAsync(PaymentEvent paymentEvent, CancellationToken cancellationToken);
}

public sealed class InProcessPaymentEventPublisher : IPaymentEventPublisher
{
    private readonly IEnumerable<IPaymentEventHandler> _handlers;
    private readonly ILogger<InProcessPaymentEventPublisher> _logger;

    public InProcessPaymentEventPublisher(
        IEnumerable<IPaymentEventHandler> handlers,
        ILogger<InProcessPaymentEventPublisher> logger)
    {
        _handlers = handlers;
        _logger = logger;
    }

    public async Task PublishAsync(PaymentEvent paymentEvent, CancellationToken cancellationToken)
    {
        foreach (var handler in _handlers)
        {
            try
            {
                await handler.HandleAsync(paymentEvent, cancellationToken);
            }
            catch (Exception ex)
            {
                // A failing subscriber must never undo or fail a payment that is already committed.
                _logger.LogError(ex, "Handler {Handler} failed for {Event}.", handler.GetType().Name, paymentEvent.GetType().Name);
            }
        }
    }
}

// TEMPORARY subscriber so you can see events happen. Replace it with the real Notifications handler later.
public sealed class LoggingPaymentEventHandler : IPaymentEventHandler
{
    private readonly ILogger<LoggingPaymentEventHandler> _logger;

    public LoggingPaymentEventHandler(ILogger<LoggingPaymentEventHandler> logger) => _logger = logger;

    public Task HandleAsync(PaymentEvent paymentEvent, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Payment event {Event} for payment {PaymentId}.", paymentEvent.GetType().Name, paymentEvent.PaymentId);
        return Task.CompletedTask;
    }
}