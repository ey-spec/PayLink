// Logical purpose: ASP.NET Core controller for wallet balance, ledger transaction history, and top-up endpoints.
// Business purpose: Implements US-03 (available & held balance derived from ledger), US-04 (paginated ledger history
//                   newest first), US-05 (Customer simulated card top-up), and US-06 (Agent cash top-up with audit).

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PayLink.Api.Infrastructure.Auth;
using PayLink.Api.Infrastructure.Persistence;
using PayLink.Api.Modules.Accounts.Application;
using PayLink.Api.Modules.Accounts.Domain;
using PayLink.Api.Modules.Audit.Domain;
using PayLink.Api.Modules.Payments.Domain;

namespace PayLink.Api.Controllers;

[ApiController]
[Route("api/v1")]
[Authorize]
public sealed class WalletsController : ControllerBase
{
    private readonly PayLinkDbContext _db;

    public WalletsController(PayLinkDbContext db)
    {
        _db = db;
    }

    public sealed record CardTopUpRequest(string CardToken, decimal Amount);
    public sealed record AgentTopUpRequest(string CustomerPhone, decimal Amount);

    // GET /api/v1/wallets/me (Customer, Agent)
    [HttpGet("wallets/me")]
    [Authorize(Roles = $"{nameof(AccountRole.Customer)},{nameof(AccountRole.Agent)}")]
    public async Task<IActionResult> GetMyWallet(CancellationToken cancellationToken)
    {
        var accountId = User.GetAccountId();

        var wallet = await _db.Set<Wallet>()
            .AsNoTracking()
            .FirstOrDefaultAsync(w => w.AccountId == accountId, cancellationToken);

        if (wallet is null)
        {
            return Problem(
                title: "Wallet not found",
                detail: "No wallet exists for the authenticated account.",
                statusCode: StatusCodes.Status404NotFound);
        }

        // FR-5: Balance is always computed by summing append-only ledger entries.
        var (available, held) = await WalletBalanceQueries.GetBalanceAsync(_db, wallet.Id, cancellationToken);

        return Ok(new
        {
            available,
            held
        });
    }

    // GET /api/v1/wallets/me/transactions?page&size (Customer, Agent)
    [HttpGet("wallets/me/transactions")]
    [Authorize(Roles = $"{nameof(AccountRole.Customer)},{nameof(AccountRole.Agent)}")]
    public async Task<IActionResult> GetMyTransactions(
        [FromQuery] int page = 1,
        [FromQuery] int size = 20,
        CancellationToken cancellationToken = default)
    {
        if (page < 1 || size < 1 || size > 100)
        {
            return Problem(
                title: "Invalid pagination parameters",
                detail: "Page must be >= 1 and size must be between 1 and 100.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var accountId = User.GetAccountId();

        var wallet = await _db.Set<Wallet>()
            .AsNoTracking()
            .FirstOrDefaultAsync(w => w.AccountId == accountId, cancellationToken);

        if (wallet is null)
        {
            return Problem(
                title: "Wallet not found",
                detail: "No wallet exists for the authenticated account.",
                statusCode: StatusCodes.Status404NotFound);
        }

        var query = _db.Set<LedgerEntry>()
            .AsNoTracking()
            .Where(e => e.WalletId == wallet.Id);

        var totalCount = await query.CountAsync(cancellationToken);

        // US-04: Return entries newest first, joining Payments only to resolve the public payment reference.
        var items = await (
            from entry in query
            join payment in _db.Set<Payment>().AsNoTracking()
                on entry.PaymentId equals payment.Id into paymentGroup
            from payment in paymentGroup.DefaultIfEmpty()
            orderby entry.CreatedAt descending
            select new
            {
                type = entry.Type.ToString(),
                availableDelta = entry.AvailableDelta,
                heldDelta = entry.HeldDelta,
                date = entry.CreatedAt,
                paymentReference = payment != null ? (Guid?)payment.Reference : null
            })
            .Skip((page - 1) * size)
            .Take(size)
            .ToListAsync(cancellationToken);

        return Ok(new
        {
            page,
            size,
            totalCount,
            items
        });
    }

    // POST /api/v1/wallets/me/topups/card (Customer)
    [HttpPost("wallets/me/topups/card")]
    [Authorize(Roles = nameof(AccountRole.Customer))]
    public async Task<IActionResult> TopUpByCard(
        [FromBody] CardTopUpRequest request,
        CancellationToken cancellationToken)
    {
        var cardToken = request.CardToken?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(cardToken) || !IsValidMoneyAmount(request.Amount))
        {
            return Problem(
                title: "Invalid top-up request",
                detail: "A valid cardToken and a positive amount with at most 2 decimal places are required.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        // US-05: Simulated card gateway check — declined cards return 422 and write no ledger entry.
        if (IsDeclinedCardToken(cardToken))
        {
            return Problem(
                title: "Card declined",
                detail: "The simulated card was declined by the issuer.",
                statusCode: StatusCodes.Status422UnprocessableEntity);
        }

        var accountId = User.GetAccountId();
        var wallet = await _db.Set<Wallet>()
            .FirstOrDefaultAsync(w => w.AccountId == accountId, cancellationToken);

        if (wallet is null)
        {
            return Problem(
                title: "Wallet not found",
                detail: "No wallet exists for the authenticated customer.",
                statusCode: StatusCodes.Status404NotFound);
        }

        // US-07 & US-36: Append-only TOPUP ledger entry + audit record for every money movement.
        var entry = new LedgerEntry(
            walletId: wallet.Id,
            paymentId: null,
            type: LedgerEntryType.TopUp,
            availableDelta: request.Amount,
            heldDelta: 0.00m);

        var audit = new AuditRecord(
            actorId: accountId,
            action: "CustomerCardTopUp",
            entityType: nameof(Wallet),
            entityId: wallet.Id,
            oldValue: null,
            newValue: request.Amount.ToString("F2"),
            reason: $"Customer topped up wallet by simulated card ({cardToken}).");

        _db.Add(entry);
        _db.Add(audit);
        await _db.SaveChangesAsync(cancellationToken);

        var (available, held) = await WalletBalanceQueries.GetBalanceAsync(_db, wallet.Id, cancellationToken);

        return Ok(new
        {
            available,
            held
        });
    }

    // POST /api/v1/agent/topups (Agent)
    [HttpPost("agent/topups")]
    [Authorize(Roles = nameof(AccountRole.Agent))]
    public async Task<IActionResult> TopUpByAgent(
        [FromBody] AgentTopUpRequest request,
        CancellationToken cancellationToken)
    {
        var customerPhone = request.CustomerPhone?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(customerPhone) || !IsValidMoneyAmount(request.Amount))
        {
            return Problem(
                title: "Invalid agent top-up request",
                detail: "customerPhone and a positive amount with at most 2 decimal places are required.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var customer = await _db.Set<Account>()
            .AsNoTracking()
            .FirstOrDefaultAsync(
                a => a.Phone == customerPhone && a.Role == AccountRole.Customer,
                cancellationToken);

        if (customer is null)
        {
            return Problem(
                title: "Customer not found",
                detail: $"No customer account was found for phone '{customerPhone}'.",
                statusCode: StatusCodes.Status404NotFound);
        }

        var wallet = await _db.Set<Wallet>()
            .FirstOrDefaultAsync(w => w.AccountId == customer.Id, cancellationToken);

        if (wallet is null)
        {
            return Problem(
                title: "Wallet not found",
                detail: "No wallet exists for the target customer.",
                statusCode: StatusCodes.Status404NotFound);
        }

        var agentId = User.GetAccountId();

        // US-06 & US-36: Credit the customer's wallet and record the agent as the actor in the audit trail.
        var entry = new LedgerEntry(
            walletId: wallet.Id,
            paymentId: null,
            type: LedgerEntryType.TopUp,
            availableDelta: request.Amount,
            heldDelta: 0.00m);

        var audit = new AuditRecord(
            actorId: agentId,
            action: "AgentCashTopUp",
            entityType: nameof(Wallet),
            entityId: wallet.Id,
            oldValue: null,
            newValue: request.Amount.ToString("F2"),
            reason: $"Agent {agentId} credited cash top-up to customer {customer.Id}.");

        _db.Add(entry);
        _db.Add(audit);
        await _db.SaveChangesAsync(cancellationToken);

        var (available, held) = await WalletBalanceQueries.GetBalanceAsync(_db, wallet.Id, cancellationToken);

        return Ok(new
        {
            customerId = customer.Id,
            walletId = wallet.Id,
            amount = request.Amount,
            available,
            held
        });
    }

    // Ensures money is strictly positive and has at most 2 decimal places (Common rule).
    private static bool IsValidMoneyAmount(decimal amount) =>
        amount > 0m && decimal.Round(amount, 2) == amount;

    // Simulated card decline rule for US-05 testing without an external payment gateway.
    private static bool IsDeclinedCardToken(string cardToken) =>
        cardToken.Equals("declined", StringComparison.OrdinalIgnoreCase) ||
        cardToken.StartsWith("tok_declined", StringComparison.OrdinalIgnoreCase);
}
