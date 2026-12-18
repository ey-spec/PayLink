// Logical purpose: Application service for Section 7 (Account blocks).
// Business purpose: Implements FR-21, US-24, D-10, and US-36.
//   - Support looks up an account by phone and sees its active blocks (ManualSupport + non-expired TemporaryVelocity).
//   - Support adds a ManualSupport block with no expiry (writes an AuditRecord).
//   - Support lifts all active blocks (velocity included) and writes an AuditRecord for EACH lifted block.

using Microsoft.EntityFrameworkCore;
using PayLink.Api.Infrastructure.Persistence;
using PayLink.Api.Modules.Accounts.Domain;
using PayLink.Api.Modules.Audit.Domain;
using PayLink.Api.Modules.Fraud.Domain;

namespace PayLink.Api.Modules.Fraud.Application;

public enum AccountBlockResultKind { Ok, Created, BadRequest, NotFound }

public sealed record AccountWithBlocks(Account Account, IReadOnlyList<AccountBlock> ActiveBlocks);

public sealed record AccountBlockResult(
    AccountBlockResultKind Kind,
    AccountWithBlocks? AccountInfo = null,
    AccountBlock? Block = null,
    IReadOnlyList<AccountBlock>? LiftedBlocks = null,
    string? Message = null)
{
    public static AccountBlockResult Fail(AccountBlockResultKind kind, string detail) =>
        new(kind, Message: detail);
}

public sealed class AccountBlockService
{
    private const int MaxReasonLength = 500;
    private readonly PayLinkDbContext _db;

    public AccountBlockService(PayLinkDbContext db) => _db = db;

    // GET /support/accounts?phone (Support)
    public async Task<AccountBlockResult> FindByPhoneAsync(string? phone, CancellationToken cancellationToken)
    {
        var trimmedPhone = phone?.Trim() ?? string.Empty;
        if (trimmedPhone.Length == 0)
        {
            return AccountBlockResult.Fail(AccountBlockResultKind.BadRequest, "The 'phone' query parameter is required.");
        }

        var account = await _db.Set<Account>()
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Phone == trimmedPhone && a.Role != AccountRole.System, cancellationToken);

        if (account is null)
        {
            return AccountBlockResult.Fail(AccountBlockResultKind.NotFound, $"No account found for phone '{trimmedPhone}'.");
        }

        var now = DateTime.UtcNow;
        var activeBlocks = await _db.Set<AccountBlock>()
            .AsNoTracking()
            .Where(b => b.AccountId == account.Id && b.LiftedAt == null && (b.Until == null || b.Until > now))
            .OrderByDescending(b => b.BlockedAt)
            .ToListAsync(cancellationToken);

        return new AccountBlockResult(AccountBlockResultKind.Ok, AccountInfo: new AccountWithBlocks(account, activeBlocks));
    }

    // POST /support/accounts/{id}/blocks (Support)
    public async Task<AccountBlockResult> AddSupportBlockAsync(
        Guid supportAccountId,
        Guid targetAccountId,
        string? reason,
        CancellationToken cancellationToken)
    {
        var trimmedReason = reason?.Trim() ?? string.Empty;
        if (trimmedReason.Length == 0 || trimmedReason.Length > MaxReasonLength)
        {
            return AccountBlockResult.Fail(AccountBlockResultKind.BadRequest, $"A block reason is required (maximum {MaxReasonLength} characters).");
        }

        var account = await _db.Set<Account>()
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == targetAccountId, cancellationToken);

        if (account is null)
        {
            return AccountBlockResult.Fail(AccountBlockResultKind.NotFound, $"Account '{targetAccountId}' was not found.");
        }

        // Design decision (record in docs): System account cannot be blocked.
        if (account.Role == AccountRole.System)
        {
            return AccountBlockResult.Fail(AccountBlockResultKind.BadRequest, "The system account cannot be blocked.");
        }

        // Factory Method pattern: guarantees ManualSupport block has no expiry (Until = null, D-10).
        var block = AccountBlock.CreateSupportBlock(account.Id, supportAccountId, trimmedReason);
        _db.Add(block);

        // US-36 & US-24: Audit record with who, when, and why.
        _db.Add(new AuditRecord(
            supportAccountId,
            "AccountBlocked",
            nameof(AccountBlock),
            block.Id,
            null,
            BlockType.ManualSupport.ToString(),
            trimmedReason));

        await _db.SaveChangesAsync(cancellationToken);
        return new AccountBlockResult(AccountBlockResultKind.Created, Block: block);
    }

    // DELETE /support/accounts/{id}/blocks (Support)
    public async Task<AccountBlockResult> LiftAllActiveBlocksAsync(
        Guid supportAccountId,
        Guid targetAccountId,
        string? reason,
        CancellationToken cancellationToken)
    {
        var trimmedReason = reason?.Trim() ?? string.Empty;
        if (trimmedReason.Length == 0 || trimmedReason.Length > MaxReasonLength)
        {
            return AccountBlockResult.Fail(AccountBlockResultKind.BadRequest, $"An unblock reason is required (maximum {MaxReasonLength} characters).");
        }

        var exists = await _db.Set<Account>()
            .AsNoTracking()
            .AnyAsync(a => a.Id == targetAccountId, cancellationToken);

        if (!exists)
        {
            return AccountBlockResult.Fail(AccountBlockResultKind.NotFound, $"Account '{targetAccountId}' was not found.");
        }

        var now = DateTime.UtcNow;

        await using var tx = await _db.Database.BeginTransactionAsync(cancellationToken);

        // D-10 & US-24: Lift ALL active blocks (both ManualSupport and non-expired TemporaryVelocity)
        // and write one AuditRecord per lifted block.
        var activeBlocks = await _db.Set<AccountBlock>()
            .Where(b => b.AccountId == targetAccountId && b.LiftedAt == null && (b.Until == null || b.Until > now))
            .ToListAsync(cancellationToken);

        foreach (var block in activeBlocks)
        {
            block.Lift(supportAccountId, now);
            _db.Add(new AuditRecord(
                supportAccountId,
                "AccountBlockLifted",
                nameof(AccountBlock),
                block.Id,
                block.Type.ToString(),
                "Lifted",
                trimmedReason));
        }

        await _db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);

        return new AccountBlockResult(AccountBlockResultKind.Ok, LiftedBlocks: activeBlocks);
    }
}
