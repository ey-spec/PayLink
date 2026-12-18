// Logical purpose: Application service for Section 6 (Refunds of completed payments).
// Business purpose: Implements FR-27, US-37, D-18, D-22, and US-36.
//   - Customers request a refund for a Completed payment (bill amount only; fee & commission are kept).
//   - Support lists requests and approves or rejects them.
//   - Approval uses pessimistic row locking (D-33 pattern: SELECT ... FOR UPDATE) inside a DB transaction
//     so concurrent approvals cannot double-refund, debits PayLink's SYSTEM wallet, credits the customer's
//     wallet via PaymentLedger (D-22 + US-36), and records an audit entry stating PayLink absorbed the cost.

using Microsoft.EntityFrameworkCore;
using PayLink.Api.Infrastructure.Persistence;
using PayLink.Api.Modules.Accounts.Application;
using PayLink.Api.Modules.Accounts.Domain;
using PayLink.Api.Modules.Audit.Domain;
using PayLink.Api.Modules.Payments.Domain;

namespace PayLink.Api.Modules.Payments.Application;

public enum RefundResultKind { Created, Ok, BadRequest, NotFound, Conflict }

public sealed record RefundResult(
    RefundResultKind Kind,
    RefundRequest? Request = null,
    string? Message = null,
    string? DecisionReason = null)
{
    public static RefundResult Fail(RefundResultKind kind, string detail) => new(kind, null, detail);
}

public sealed class RefundService
{
    private const int MaxReasonLength = 500;

    private readonly PayLinkDbContext _db;
    private readonly SystemAccountProvider _system;

    public RefundService(PayLinkDbContext db, SystemAccountProvider system)
    {
        _db = db;
        _system = system;
    }

    // Customer creates a Pending refund request for their own Completed payment (US-37).
    public async Task<RefundResult> CreateRequestAsync(
        Guid customerId,
        Guid paymentId,
        string? reason,
        CancellationToken cancellationToken)
    {
        var trimmedReason = reason?.Trim() ?? string.Empty;
        if (trimmedReason.Length == 0 || trimmedReason.Length > MaxReasonLength)
        {
            return RefundResult.Fail(RefundResultKind.BadRequest, $"A refund reason is required (maximum {MaxReasonLength} characters).");
        }

        // Same 404 rule as GET /payments/{id}: non-owners cannot probe whether a payment ID exists.
        var payment = await _db.Set<Payment>()
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == paymentId && p.CustomerId == customerId, cancellationToken);

        if (payment is null)
        {
            return RefundResult.Fail(RefundResultKind.NotFound, $"Payment '{paymentId}' was not found.");
        }

        if (payment.State != PaymentState.Completed)
        {
            return RefundResult.Fail(
                RefundResultKind.Conflict,
                $"Only Completed payments can be refunded. Current state is {payment.State}.");
        }

        // Design decision (record in docs): block both Approved and already-Pending requests to prevent
        // duplicate pending queues for the same payment, while still allowing a new request if a prior one was Rejected.
        var hasActiveOrApprovedRefund = await _db.Set<RefundRequest>()
            .AsNoTracking()
            .AnyAsync(
                r => r.PaymentId == payment.Id &&
                     (r.Status == RefundRequestStatus.Approved || r.Status == RefundRequestStatus.Pending),
                cancellationToken);

        if (hasActiveOrApprovedRefund)
        {
            return RefundResult.Fail(
                RefundResultKind.Conflict,
                "This payment already has a pending or approved refund request.");
        }

        // D-18: Refund amount is the bill amount only (payment.Amount); PayLink keeps the fee and any commission.
        var request = new RefundRequest(payment.Id, customerId, payment.Amount, trimmedReason);
        _db.Add(request);
        _db.Add(new AuditRecord(
            customerId,
            "RefundRequested",
            nameof(RefundRequest),
            request.Id,
            null,
            RefundRequestStatus.Pending.ToString(),
            trimmedReason));

        await _db.SaveChangesAsync(cancellationToken);
        return new RefundResult(RefundResultKind.Created, request);
    }

    // Support lists refund requests, optionally filtered by status, newest first.
    public async Task<IReadOnlyList<RefundRequest>> ListAsync(
        RefundRequestStatus? status,
        CancellationToken cancellationToken)
    {
        var query = _db.Set<RefundRequest>().AsNoTracking();
        if (status is not null)
        {
            query = query.Where(r => r.Status == status.Value);
        }

        return await query
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync(cancellationToken);
    }

    // Support approves a Pending refund request: SYSTEM wallet pays customer wallet the bill amount (D-18, D-22, US-37).
    public async Task<RefundResult> ApproveAsync(
        Guid supportAccountId,
        Guid refundRequestId,
        CancellationToken cancellationToken)
    {
        // SystemAccountProvider must be called BEFORE starting the transaction / modifying tracked entities.
        var (_, systemWallet) = await _system.GetAsync(cancellationToken);

        await using var tx = await _db.Database.BeginTransactionAsync(cancellationToken);

        // Pessimistic row lock (D-33 pattern): prevents two concurrent Support approvals from double-refunding.
        var request = await LockAndLoadRefundRequestAsync(refundRequestId, cancellationToken);
        if (request is null)
        {
            return RefundResult.Fail(RefundResultKind.NotFound, $"Refund request '{refundRequestId}' was not found.");
        }

        if (request.Status != RefundRequestStatus.Pending)
        {
            return RefundResult.Fail(
                RefundResultKind.Conflict,
                $"Refund request '{refundRequestId}' has already been decided ({request.Status}).");
        }

        var payment = await _db.Set<Payment>()
            .AsNoTracking()
            .FirstAsync(p => p.Id == request.PaymentId, cancellationToken);

        if (payment.State != PaymentState.Completed)
        {
            return RefundResult.Fail(
                RefundResultKind.Conflict,
                $"Payment '{payment.Id}' is in state {payment.State} and cannot be refunded.");
        }

        var alreadyApproved = await _db.Set<RefundRequest>()
            .AsNoTracking()
            .AnyAsync(
                r => r.PaymentId == payment.Id && r.Id != request.Id && r.Status == RefundRequestStatus.Approved,
                cancellationToken);

        if (alreadyApproved)
        {
            return RefundResult.Fail(
                RefundResultKind.Conflict,
                $"Payment '{payment.Id}' already has an approved refund.");
        }

        // Domain state transition (RefundRequest stays separate; Payment stays Completed per D-18).
        request.Approve(supportAccountId);

        var customerWalletId = await _db.Set<Wallet>()
            .AsNoTracking()
            .Where(w => w.AccountId == payment.CustomerId)
            .Select(w => w.Id)
            .FirstAsync(cancellationToken);

        // D-22 & US-36: Every ledger entry is paired with an AuditRecord via PaymentLedger.Add.
        PaymentLedger.Add(
            _db,
            supportAccountId,
            systemWallet.Id,
            payment.Id,
            LedgerEntryType.Refund,
            -request.Amount,
            0.00m,
            $"Post-Completed refund approved: PayLink absorbed the cost because the biller was already paid.");

        PaymentLedger.Add(
            _db,
            supportAccountId,
            customerWalletId,
            payment.Id,
            LedgerEntryType.Refund,
            request.Amount,
            0.00m,
            $"Refund of bill amount for Completed payment {payment.Reference} (fee and commission kept).");

        // US-37: Explicit audit record showing who approved, why, and that PayLink absorbed the cost.
        _db.Add(new AuditRecord(
            supportAccountId,
            "RefundApproved",
            nameof(RefundRequest),
            request.Id,
            RefundRequestStatus.Pending.ToString(),
            RefundRequestStatus.Approved.ToString(),
            $"PayLink absorbed the cost (biller already paid). Customer reason: {request.Reason}"));

        await _db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);

        return new RefundResult(RefundResultKind.Ok, request);
    }

    // Support rejects a Pending refund request: no money moves, audit record captures support's reason (US-37).
    public async Task<RefundResult> RejectAsync(
        Guid supportAccountId,
        Guid refundRequestId,
        string? reason,
        CancellationToken cancellationToken)
    {
        var trimmedReason = reason?.Trim() ?? string.Empty;
        if (trimmedReason.Length == 0 || trimmedReason.Length > MaxReasonLength)
        {
            return RefundResult.Fail(RefundResultKind.BadRequest, $"A rejection reason is required (maximum {MaxReasonLength} characters).");
        }

        await using var tx = await _db.Database.BeginTransactionAsync(cancellationToken);

        var request = await LockAndLoadRefundRequestAsync(refundRequestId, cancellationToken);
        if (request is null)
        {
            return RefundResult.Fail(RefundResultKind.NotFound, $"Refund request '{refundRequestId}' was not found.");
        }

        if (request.Status != RefundRequestStatus.Pending)
        {
            return RefundResult.Fail(
                RefundResultKind.Conflict,
                $"Refund request '{refundRequestId}' has already been decided ({request.Status}).");
        }

        // Design decision (record in docs): RefundRequest.Reason holds the customer's reason; we preserve it
        // and store Support's rejection reason in AuditRecord.Reason (and return it in the HTTP response).
        request.Reject(supportAccountId);

        _db.Add(new AuditRecord(
            supportAccountId,
            "RefundRejected",
            nameof(RefundRequest),
            request.Id,
            RefundRequestStatus.Pending.ToString(),
            RefundRequestStatus.Rejected.ToString(),
            trimmedReason));

        await _db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);

        return new RefundResult(RefundResultKind.Ok, request, DecisionReason: trimmedReason);
    }

    private async Task<RefundRequest?> LockAndLoadRefundRequestAsync(Guid refundRequestId, CancellationToken cancellationToken)
    {
        await _db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM refund_requests WHERE id = {refundRequestId} FOR UPDATE", cancellationToken);

        return await _db.Set<RefundRequest>()
            .FirstOrDefaultAsync(r => r.Id == refundRequestId, cancellationToken);
    }
}
