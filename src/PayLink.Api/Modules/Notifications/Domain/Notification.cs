namespace PayLink.Api.Modules.Notifications.Domain;

public class Notification
{
    public Guid Id { get; private set; }
    public Guid TemplateId { get; private set; }
    public Guid RecipientId { get; private set; }
    public Guid PaymentId { get; private set; }
    public Channel Channel { get; private set; }
    public string Body { get; private set; } = string.Empty;
    public NotificationStatus Status { get; private set; }

    private Notification() { }

    public Notification(Guid templateId, Guid recipientId, Guid paymentId, Channel channel, string body)
    {
        Id = Guid.NewGuid();
        TemplateId = templateId;
        RecipientId = recipientId;
        PaymentId = paymentId;
        Channel = channel;
        Body = body;
        Status = NotificationStatus.Pending;
    }

    public void MarkDelivered() => Status = NotificationStatus.Delivered;

    public void MarkUndelivered() => Status = NotificationStatus.Undelivered;
}