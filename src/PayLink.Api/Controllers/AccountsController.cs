// Logical purpose: ASP.NET Core controller for authenticated account profile and admin account-level management.
// Business purpose: Lets any logged-in user view their own profile (GET /me) and lets Admins upgrade a Customer
//                   from Basic to Verified (US-02), raising their daily limit from 5,000 to 30,000 EGP with an audit trail.

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PayLink.Api.Infrastructure.Auth;
using PayLink.Api.Infrastructure.Persistence;
using PayLink.Api.Modules.Accounts.Domain;
using PayLink.Api.Modules.Audit.Domain;

namespace PayLink.Api.Controllers;

[ApiController]
[Route("api/v1")]
[Authorize]
public sealed class AccountsController : ControllerBase
{
    private readonly PayLinkDbContext _db;

    public AccountsController(PayLinkDbContext db)
    {
        _db = db;
    }

    // GET /api/v1/me (any logged-in user)
    [HttpGet("me")]
    public async Task<IActionResult> GetMe(CancellationToken cancellationToken)
    {
        var accountId = User.GetAccountId();

        var account = await _db.Set<Account>()
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == accountId, cancellationToken);

        if (account is null)
        {
            return Problem(
                title: "Account not found",
                detail: "The authenticated account no longer exists.",
                statusCode: StatusCodes.Status404NotFound);
        }

        return Ok(new
        {
            id = account.Id,
            name = account.Name,
            phone = account.Phone,
            role = account.Role.ToString(),
            level = account.Level.ToString()
        });
    }

    // PATCH /api/v1/admin/accounts/{id}/level (Admin)
    [HttpPatch("admin/accounts/{id:guid}/level")]
    [Authorize(Roles = nameof(AccountRole.Admin))]
    public async Task<IActionResult> UpgradeAccountLevel(Guid id, CancellationToken cancellationToken)
    {
        var account = await _db.Set<Account>()
            .FirstOrDefaultAsync(a => a.Id == id, cancellationToken);

        if (account is null)
        {
            return Problem(
                title: "Account not found",
                detail: $"Account '{id}' was not found.",
                statusCode: StatusCodes.Status404NotFound);
        }

        // US-02: If already Verified, return 200 without modifying anything or writing a redundant audit row.
        if (!account.UpgradeToVerified())
        {
            return Ok(new
            {
                id = account.Id,
                level = account.Level.ToString(),
                upgraded = false,
                message = "Account is already Verified."
            });
        }

        // US-36: Every admin action writes an append-only audit record.
        var adminId = User.GetAccountId();
        var audit = new AuditRecord(
            actorId: adminId,
            action: "AccountLevelUpgraded",
            entityType: nameof(Account),
            entityId: account.Id,
            oldValue: nameof(VerificationLevel.Basic),
            newValue: nameof(VerificationLevel.Verified),
            reason: "Admin upgraded account verification level from Basic to Verified.");

        _db.Add(audit);
        await _db.SaveChangesAsync(cancellationToken);

        return Ok(new
        {
            id = account.Id,
            level = account.Level.ToString(),
            upgraded = true,
            message = "Account upgraded to Verified."
        });
    }
}
