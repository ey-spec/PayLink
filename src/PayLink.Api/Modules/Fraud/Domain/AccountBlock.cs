namespace PayLink.Api.Modules.Fraud.Domain;

// Decision D-10 & US-24: Support blocks (ManualSupport, no expiry) and velocity blocks (TemporaryVelocity,
// 10-minute expiry) are independent rows. An account is blocked if ANY row is active.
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

    // Factory Method pattern: guarantees ManualSupport blocks never have an expiry (D-10, US-24)
    // and TemporaryVelocity blocks always have an expiry duration (US-23).
    public static AccountBlock CreateSupportBlock(Guid accountId, Guid supportAccountId, string reason) =>
        new(accountId, supportAccountId, BlockType.ManualSupport, reason, until: null);

    public static AccountBlock CreateVelocityBlock(Guid accountId, Guid systemAccountId, string reason, TimeSpan duration) =>
        new(accountId, systemAccountId, BlockType.TemporaryVelocity, reason, until: DateTime.UtcNow.Add(duration));

    public bool IsActiveAt(DateTime utcNow) =>
        LiftedAt is null && (Until is null || Until > utcNow);

    // Domain encapsulation: marks this block as lifted by Support and prevents lifting twice.
    public void Lift(Guid supportAccountId, DateTime utcNow)
    {
        if (LiftedAt is not null)
        {
            throw new InvalidOperationException($"Account block '{Id}' was already lifted at {LiftedAt:O}.");
        }

        LiftedBy = supportAccountId;
        LiftedAt = utcNow;
    }
}