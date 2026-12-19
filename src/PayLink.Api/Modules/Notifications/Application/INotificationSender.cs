// Logical purpose: ADAPTER interface for outbound notification channels (SMS, Push, Email) and default adapters.
// Business purpose: Decouples Notifications from any specific SMS/push vendor (FR-22). Swapping in a real
//                   provider (e.g. Twilio, FCM) only replaces the registered INotificationSender implementation.

using PayLink.Api.Modules.Notifications.Domain;

namespace PayLink.Api.Modules.Notifications.Application;

public interface INotificationSender
{
    Channel Channel { get; }
    Task<bool> SendAsync(Guid recipientId, string recipientPhone, string body, CancellationToken cancellationToken);
}

// Default development stand-in for an SMS gateway. Replace with a real SMS adapter in production.
public sealed class LoggingSmsSender : INotificationSender
{
    private readonly ILogger<LoggingSmsSender> _logger;

    public LoggingSmsSender(ILogger<LoggingSmsSender> logger) => _logger = logger;

    public Channel Channel => Channel.Sms;

    public Task<bool> SendAsync(Guid recipientId, string recipientPhone, string body, CancellationToken cancellationToken)
    {
        _logger.LogInformation("SMS to {RecipientId} ({Phone}): {Body}", recipientId, recipientPhone, body);
        return Task.FromResult(true);
    }
}

// Default development stand-in for a Push notification gateway. Replace with FCM/APNs in production.
public sealed class LoggingPushSender : INotificationSender
{
    private readonly ILogger<LoggingPushSender> _logger;

    public LoggingPushSender(ILogger<LoggingPushSender> logger) => _logger = logger;

    public Channel Channel => Channel.Push;

    public Task<bool> SendAsync(Guid recipientId, string recipientPhone, string body, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Push to {RecipientId}: {Body}", recipientId, body);
        return Task.FromResult(true);
    }
}
