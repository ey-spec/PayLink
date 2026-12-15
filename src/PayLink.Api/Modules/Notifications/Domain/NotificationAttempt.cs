namespace PayLink.Api.Modules.Notifications.Domain;

public class NotificationAttempt
{
    public Guid Id { get; private set; }
    public Guid NotificationId { get; private set; }
    public int AttemptNo { get; private set; }
    public bool Success { get; private set; }
    public DateTime At { get; private set; }

    private NotificationAttempt() { }

    public NotificationAttempt(Guid notificationId, int attemptNo, bool success)
    {
        Id = Guid.NewGuid();
        NotificationId = notificationId;
        AttemptNo = attemptNo;
        Success = success;
        At = DateTime.UtcNow;
    }
}