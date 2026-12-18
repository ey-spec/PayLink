// Logical purpose: EF Core + PostgreSQL backing store for ReQueryPaymentCommand and UnknownPaymentReQueryJob.
// Business purpose: Derives due re-queries from persisted Unknown payments, payment_state_changes, and
//                   biller_calls.attempt_no so the schedule survives restarts, and applies Confirmed/Refused
//                   outcomes through PaymentOutcomeService (FR-13, US-29, D-9, D-28, D-33).

using Microsoft.EntityFrameworkCore;
using Npgsql;
using PayLink.Api.Infrastructure.Persistence;
using PayLink.Api.Modules.BillerIntegration.Domain;
using PayLink.Api.Modules.Catalog.Domain;
using PayLink.Api.Modules.Payments.Application;
using PayLink.Api.Modules.Payments.Domain;

namespace PayLink.Api.Modules.BillerIntegration.Application.Commands;

public sealed class EfReQueryCommandStore : IReQueryCommandStore
{
    private readonly PayLinkDbContext _db;
    private readonly PaymentOutcomeService _outcomes;

    public EfReQueryCommandStore(PayLinkDbContext db, PaymentOutcomeService outcomes)
    {
        _db = db;
        _outcomes = outcomes;
    }

    public async Task<IReadOnlyList<PendingReQuery>> GetDueReQueriesAsync(DateTime utcNow, CancellationToken cancellationToken)
    {
        var unknownPayments = await _db.Set<Payment>()
            .AsNoTracking()
            .Where(p => p.State == PaymentState.Unknown)
            .Select(p => new { p.Id, p.CreatedAt })
            .ToListAsync(cancellationToken);

        if (unknownPayments.Count == 0)
        {
            return [];
        }

        var unknownIds = unknownPayments.Select(p => p.Id).ToList();

        var unknownSinceByPayment = await _db.Set<PaymentStateChange>()
            .AsNoTracking()
            .Where(s => unknownIds.Contains(s.PaymentId) && s.ToState == PaymentState.Unknown)
            .GroupBy(s => s.PaymentId)
            .Select(g => new { PaymentId = g.Key, At = g.Max(x => x.At) })
            .ToDictionaryAsync(x => x.PaymentId, x => x.At, cancellationToken);

        var callStatsByPayment = await _db.Set<BillerCall>()
            .AsNoTracking()
            .Where(c => unknownIds.Contains(c.PaymentId))
            .GroupBy(c => c.PaymentId)
            .Select(g => new
            {
                PaymentId = g.Key,
                CompletedReQueries = g.Count(c => c.AttemptNo > 1),
                HighestAttemptNo = g.Max(c => c.AttemptNo)
            })
            .ToDictionaryAsync(x => x.PaymentId, cancellationToken);

        var due = new List<PendingReQuery>();
        foreach (var payment in unknownPayments)
        {
            var unknownSince = unknownSinceByPayment.TryGetValue(payment.Id, out var at) ? at : payment.CreatedAt;
            var completedReQueries = callStatsByPayment.TryGetValue(payment.Id, out var stats) ? stats.CompletedReQueries : 0;
            var highestAttemptNo = stats?.HighestAttemptNo ?? 1;

            var nextAttemptNo = ReQuerySchedule.GetDueAttemptNo(unknownSince, completedReQueries, highestAttemptNo, utcNow);
            if (nextAttemptNo is { } attemptNo)
            {
                due.Add(new PendingReQuery(payment.Id, attemptNo));
            }
        }

        return due;
    }

    public async Task<ReQueryPaymentSnapshot?> LoadForExecutionAsync(Guid paymentId, int attemptNo, CancellationToken cancellationToken)
    {
        var payment = await _db.Set<Payment>()
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == paymentId, cancellationToken);

        if (payment is null || payment.State != PaymentState.Unknown)
        {
            return null;
        }

        var alreadyRecorded = await _db.Set<BillerCall>()
            .AsNoTracking()
            .AnyAsync(c => c.PaymentId == paymentId && c.AttemptNo == attemptNo, cancellationToken);

        if (alreadyRecorded)
        {
            return null;
        }

        var info = await (
            from s in _db.Set<BillerService>().AsNoTracking()
            join b in _db.Set<Biller>().AsNoTracking() on s.BillerId equals b.Id
            where s.Id == payment.BillerServiceId
            select new { BillerId = b.Id, BillerCode = b.Code }
        ).FirstOrDefaultAsync(cancellationToken);

        if (info is null)
        {
            return null;
        }

        var settings = await PaymentSettings.LoadAsync(_db, cancellationToken);
        return new ReQueryPaymentSnapshot(
            payment.Id,
            payment.Reference,
            payment.BillerServiceId,
            payment.Amount,
            info.BillerId,
            info.BillerCode,
            settings.BillerTimeoutSeconds);
    }

    public async Task RecordBillerCallAsync(BillerCall billerCall, CancellationToken cancellationToken)
    {
        _db.Add(billerCall);
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Another worker already recorded this (payment_id, attempt_no) concurrently.
            _db.Entry(billerCall).State = EntityState.Detached;
        }
    }

    public async Task CompletePaymentAsync(Guid paymentId, string reason, CancellationToken cancellationToken)
    {
        var payment = await _db.Set<Payment>().FirstOrDefaultAsync(p => p.Id == paymentId, cancellationToken);
        if (payment is null)
        {
            return;
        }

        try
        {
            await _outcomes.CompleteAsync(payment, reason, cancellationToken);
        }
        catch (InvalidPaymentTransitionException)
        {
            // Callback or reconciliation already moved the payment out of Unknown (D-9, D-33).
        }
    }

    public async Task FailPaymentAsync(Guid paymentId, string reason, CancellationToken cancellationToken)
    {
        var payment = await _db.Set<Payment>().FirstOrDefaultAsync(p => p.Id == paymentId, cancellationToken);
        if (payment is null)
        {
            return;
        }

        try
        {
            await _outcomes.FailAsync(payment, reason, cancellationToken);
        }
        catch (InvalidPaymentTransitionException)
        {
            // Callback or reconciliation already moved the payment out of Unknown (D-9, D-33).
        }
    }
}
