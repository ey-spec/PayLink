namespace PayLink.Api.Modules.Fraud.Domain;

public class AccountBlock
{
    public Guid Id { get; private set; }
    public Guid AccountId { get; private set; }
    public Guid BlockedBy { get; private set; }
    public Guid? LiftedBy { get; private set; }
    public BlockType Type { get; private set; }
    public string Reason { get; private set; } = string.Empty;
    public DateTime BlockedAt { get; private set; }
    public DateTime? Until { get; private set; }    // null for support blocks (D-10)
    public DateTime? LiftedAt { get; private set; }

    private AccountBlock() { }

    public AccountBlock(Guid accountId, Guid blockedBy, BlockType type, string reason, DateTime? until)
    {
        Id = Guid.NewGuid();
        AccountId = accountId;
        BlockedBy = blockedBy;
        Type = type;
        Reason = reason;
        BlockedAt = DateTime.UtcNow;
        Until = until;
    }
}