namespace PayLink.Api.Modules.Audit.Domain;

// Append-only: who did what, when and why (FR-25, US-36, NFR-5).
public class AuditRecord
{
    public Guid Id { get; private set; }
    public Guid ActorId { get; private set; }
    public string Action { get; private set; } = string.Empty;
    public string EntityType { get; private set; } = string.Empty; // polymorphic, no FK
    public Guid EntityId { get; private set; }                     // polymorphic, no FK
    public string? OldValue { get; private set; }
    public string? NewValue { get; private set; }
    public string Reason { get; private set; } = string.Empty;
    public DateTime At { get; private set; }

    private AuditRecord() { }

    public AuditRecord(Guid actorId, string action, string entityType, Guid entityId,
        string? oldValue, string? newValue, string reason)
    {
        Id = Guid.NewGuid();
        ActorId = actorId;
        Action = action;
        EntityType = entityType;
        EntityId = entityId;
        OldValue = oldValue;
        NewValue = newValue;
        Reason = reason;
        At = DateTime.UtcNow;
    }
}