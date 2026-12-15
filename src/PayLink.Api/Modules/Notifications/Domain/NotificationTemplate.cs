namespace PayLink.Api.Modules.Notifications.Domain;

public class NotificationTemplate
{
    public Guid Id { get; private set; }
    public string Code { get; private set; } = string.Empty; // e.g. PAYMENT_COMPLETED
    public Channel Channel { get; private set; }
    public string Text { get; private set; } = string.Empty;

    private NotificationTemplate() { }

    public NotificationTemplate(string code, Channel channel, string text)
    {
        Id = Guid.NewGuid();
        Code = code;
        Channel = channel;
        Text = text;
    }
}