namespace PayLink.Api.Modules.Accounts.Domain;

public class Account
{
    public Guid Id { get; private set; }
    public string Phone { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public AccountRole Role { get; private set; }
    public VerificationLevel Level { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public string? PasswordHash { get; private set; } // null for the SYSTEM account

    private Account() { } // used by EF Core only

    public Account(string phone, string name, AccountRole role)
    {
        Id = Guid.NewGuid();
        Phone = phone;
        Name = name;
        Role = role;
        Level = VerificationLevel.Basic; // US-01: every new account starts Basic
        CreatedAt = DateTime.UtcNow;
    }

    public void SetPasswordHash(string hash) => PasswordHash = hash;

    // Upgrades a Basic account to Verified (US-02). Returns false if already Verified so the caller can return 200 without changes.
    public bool UpgradeToVerified()
    {
        if (Level == VerificationLevel.Verified)
        {
            return false;
        }

        Level = VerificationLevel.Verified;
        return true;
    }
}