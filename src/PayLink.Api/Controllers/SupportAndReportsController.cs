// Logical purpose: ASP.NET Core controller for Section 9 (Support lookup, Reconciliation, Admin daily report).
// Business purpose: Implements FR-20 (US-35), FR-26 (US-33, US-34, D-11), and FR-28 (US-38, D-13).
//   - GET /api/v1/support/payments/{reference} acts as a read Facade across Payments, Accounts,
//     Catalog, BillerIntegration, and Notifications so Support sees the full timeline in one call.
//   - Reconciliation endpoints delegate to ReconciliationService (which uses Strategy for file parsing).
//   - GET /api/v1/admin/reports/daily computes per-biller totals over an Africa/Cairo day (D-13).

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PayLink.Api.Infrastructure.Auth;
using PayLink.Api.Infrastructure.Persistence;
using PayLink.Api.Infrastructure.Time;
using PayLink.Api.Modules.Accounts.Domain;
using PayLink.Api.Modules.BillerIntegration.Domain;
using PayLink.Api.Modules.Catalog.Domain;
using PayLink.Api.Modules.Notifications.Domain;
using PayLink.Api.Modules.Payments.Domain;
using PayLink.Api.Modules.Reconciliation.Application;
using PayLink.Api.Modules.Reconciliation.Domain;

namespace PayLink.Api.Controllers;

[ApiController]
[Route("api/v1")]
public sealed class SupportAndReportsController : ControllerBase
{
    private readonly PayLinkDbContext _db;
    private readonly ReconciliationService _reconciliation;

    public SupportAndReportsController(PayLinkDbContext db, ReconciliationService reconciliation)
    {
        _db = db;
        _reconciliation = reconciliation;
    }

    public sealed record RunReconciliationRequest(
        Guid BillerId,
        DateOnly BusinessDate,
        DateTime PeriodFrom,
        DateTime PeriodTo,
        string? Format,
        string? Content);

    // GET /api/v1/support/payments/{reference} (Support, US-35, FR-20)
    // Facade pattern: aggregates data from 5 modules into one diagnostic timeline for Support.
    [HttpGet("support/payments/{reference}")]
    [Authorize(Roles = nameof(AccountRole.Support))]
    public async Task<IActionResult> GetPaymentHistory(string reference, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(reference.Trim(), out var parsedRef))
        {
            return Problem(title: "Payment not found", detail: $"Payment '{reference}' was not found.", statusCode: StatusCodes.Status404NotFound);
        }

        var payment = await _db.Set<Payment>()
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Reference == parsedRef, cancellationToken);

        if (payment is null)
        {
            return Problem(title: "Payment not found", detail: $"Payment '{reference}' was not found.", statusCode: StatusCodes.Status404NotFound);
        }

        var service = await _db.Set<BillerService>()
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == payment.BillerServiceId, cancellationToken);

        var biller = service is null
            ? null
            : await _db.Set<Biller>().AsNoTracking().FirstOrDefaultAsync(b => b.Id == service.BillerId, cancellationToken);

        var agent = payment.AgentId is null
            ? null
            : await _db.Set<Account>()
                .AsNoTracking()
                .Where(a => a.Id == payment.AgentId.Value)
                .Select(a => new { id = a.Id, name = a.Name, phone = a.Phone })
                .FirstOrDefaultAsync(cancellationToken);

        var stateChanges = await _db.Set<PaymentStateChange>()
            .AsNoTracking()
            .Where(s => s.PaymentId == payment.Id)
            .OrderBy(s => s.At)
            .Select(s => new { from = s.FromState.ToString(), to = s.ToState.ToString(), reason = s.Reason, at = s.At })
            .ToListAsync(cancellationToken);

        var ledgerEntries = await _db.Set<LedgerEntry>()
            .AsNoTracking()
            .Where(l => l.PaymentId == payment.Id)
            .OrderBy(l => l.CreatedAt)
            .Select(l => new
            {
                id = l.Id,
                walletId = l.WalletId,
                type = l.Type.ToString(),
                availableDelta = l.AvailableDelta,
                heldDelta = l.HeldDelta,
                createdAt = l.CreatedAt
            })
            .ToListAsync(cancellationToken);

        var billerCalls = await _db.Set<BillerCall>()
            .AsNoTracking()
            .Where(c => c.PaymentId == payment.Id)
            .OrderBy(c => c.AttemptNo).ThenBy(c => c.At)
            .Select(c => new
            {
                id = c.Id,
                attemptNo = c.AttemptNo,
                status = c.Status.ToString(),
                billerReference = c.BillerReference,
                at = c.At
            })
            .ToListAsync(cancellationToken);

        var callbacks = await _db.Set<BillerCallback>()
            .AsNoTracking()
            .Where(cb => cb.PaymentId == payment.Id)
            .OrderBy(cb => cb.ReceivedAt)
            .Select(cb => new { id = cb.Id, outcome = cb.Outcome.ToString(), receivedAt = cb.ReceivedAt })
            .ToListAsync(cancellationToken);

        var notifications = await _db.Set<Notification>()
            .AsNoTracking()
            .Where(n => n.PaymentId == payment.Id)
            .ToListAsync(cancellationToken);

        var notificationIds = notifications.Select(n => n.Id).ToList();
        var attempts = notificationIds.Count == 0
            ? []
            : await _db.Set<NotificationAttempt>()
                .AsNoTracking()
                .Where(a => notificationIds.Contains(a.NotificationId))
                .OrderBy(a => a.AttemptNo).ThenBy(a => a.At)
                .ToListAsync(cancellationToken);

        return Ok(new
        {
            payment = new
            {
                id = payment.Id,
                reference = payment.Reference,
                customerId = payment.CustomerId,
                biller = biller is null ? null : new { id = biller.Id, code = biller.Code, name = biller.Name },
                service = service is null ? null : new { id = service.Id, name = service.Name },
                amount = payment.Amount,
                fee = payment.Fee,
                total = payment.Total,
                state = payment.State.ToString(),
                createdAt = payment.CreatedAt
            },
            agent,
            stateChanges,
            ledgerEntries,
            billerCalls,
            callbacks,
            notifications = notifications.Select(n => new
            {
                id = n.Id,
                channel = n.Channel.ToString(),
                status = n.Status.ToString(),
                attempts = attempts
                    .Where(a => a.NotificationId == n.Id)
                    .Select(a => new { attemptNo = a.AttemptNo, success = a.Success, at = a.At })
            })
        });
    }

    // POST /api/v1/support/reconciliations (Support, US-33, US-34, D-11)
    [HttpPost("support/reconciliations")]
    [Authorize(Roles = nameof(AccountRole.Support))]
    public async Task<IActionResult> RunReconciliation(
        [FromBody] RunReconciliationRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _reconciliation.RunAsync(
            User.GetAccountId(),
            request.BillerId,
            request.BusinessDate,
            DateTime.SpecifyKind(request.PeriodFrom, DateTimeKind.Utc),
            DateTime.SpecifyKind(request.PeriodTo, DateTimeKind.Utc),
            request.Format,
            request.Content,
            cancellationToken);

        return result.Kind switch
        {
            ReconciliationResultKind.Created => Created(
                $"/api/v1/support/reconciliations/{result.Report!.Id}",
                ToReportBody(result.Report, result.Items!)),
            ReconciliationResultKind.Ok => Ok(ToReportBody(result.Report!, result.Items!)),
            ReconciliationResultKind.BadRequest => Problem(title: "Invalid reconciliation request", detail: result.Message, statusCode: StatusCodes.Status400BadRequest),
            ReconciliationResultKind.NotFound => Problem(title: "Biller not found", detail: result.Message, statusCode: StatusCodes.Status404NotFound),
            _ => Problem(title: "Unexpected error", detail: result.Message, statusCode: StatusCodes.Status500InternalServerError)
        };
    }

    // GET /api/v1/support/reconciliations?date&billerId (Support)
    [HttpGet("support/reconciliations")]
    [Authorize(Roles = nameof(AccountRole.Support))]
    public async Task<IActionResult> ListReconciliations(
        [FromQuery] DateOnly? date,
        [FromQuery] Guid? billerId,
        CancellationToken cancellationToken)
    {
        var reports = await _reconciliation.ListReportsAsync(date, billerId, cancellationToken);
        return Ok(reports.Select(r => new
        {
            id = r.Id,
            fileId = r.FileId,
            businessDate = r.BusinessDate,
            createdAt = r.CreatedAt
        }));
    }

    // GET /api/v1/support/reconciliations/{id} (Support)
    [HttpGet("support/reconciliations/{id:guid}")]
    [Authorize(Roles = nameof(AccountRole.Support))]
    public async Task<IActionResult> GetReconciliation(Guid id, CancellationToken cancellationToken)
    {
        var found = await _reconciliation.GetReportAsync(id, cancellationToken);
        if (found is null)
        {
            return Problem(title: "Reconciliation report not found", detail: $"Report '{id}' was not found.", statusCode: StatusCodes.Status404NotFound);
        }

        return Ok(ToReportBody(found.Value.Report, found.Value.Items));
    }

    // GET /api/v1/admin/reports/daily?date (Admin, US-38, FR-28, D-13)
    [HttpGet("admin/reports/daily")]
    [Authorize(Roles = nameof(AccountRole.Admin))]
    public async Task<IActionResult> GetDailyReport([FromQuery] string? date, CancellationToken cancellationToken)
    {
        DateOnly targetDate;
        if (string.IsNullOrWhiteSpace(date))
        {
            targetDate = CairoDay.Today(DateTime.UtcNow);
        }
        else if (!DateOnly.TryParseExact(date.Trim(), "yyyy-MM-dd", out targetDate))
        {
            return Problem(
                title: "Invalid date",
                detail: "Query parameter 'date' must be in yyyy-MM-dd format.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var (startUtc, endUtc) = CairoDay.BoundsUtc(targetDate);

        var billers = await _db.Set<Biller>()
            .AsNoTracking()
            .OrderBy(b => b.Name)
            .ToListAsync(cancellationToken);

        var services = await _db.Set<BillerService>()
            .AsNoTracking()
            .ToDictionaryAsync(s => s.Id, s => s.BillerId, cancellationToken);

        var payments = await _db.Set<Payment>()
            .AsNoTracking()
            .Where(p => p.CreatedAt >= startUtc && p.CreatedAt < endUtc)
            .ToListAsync(cancellationToken);

        var paymentIds = payments.Select(p => p.Id).ToList();
        var ledgerRows = paymentIds.Count == 0
            ? []
            : await _db.Set<LedgerEntry>()
                .AsNoTracking()
                .Where(l => l.PaymentId != null && paymentIds.Contains(l.PaymentId.Value) &&
                            (l.Type == LedgerEntryType.FeeIncome || l.Type == LedgerEntryType.Commission))
                .ToListAsync(cancellationToken);

        var ledgerByPayment = ledgerRows
            .GroupBy(l => l.PaymentId!.Value)
            .ToDictionary(
                g => g.Key,
                g => (
                    FeeIncome: g.Where(x => x.Type == LedgerEntryType.FeeIncome).Sum(x => x.AvailableDelta),
                    Commission: g.Where(x => x.Type == LedgerEntryType.Commission).Sum(x => x.AvailableDelta)
                ));

        var byBiller = billers.Select(b =>
        {
            var bPayments = payments
                .Where(p => services.TryGetValue(p.BillerServiceId, out var bid) && bid == b.Id)
                .ToList();

            var completed = bPayments.Where(p => p.State == PaymentState.Completed).ToList();
            var failures = bPayments.Count(p => p.State is PaymentState.Failed or PaymentState.Refunded);
            var feesEarned = bPayments.Sum(p => ledgerByPayment.TryGetValue(p.Id, out var l) ? l.FeeIncome : 0.00m);
            var commissionsPaid = bPayments.Sum(p => ledgerByPayment.TryGetValue(p.Id, out var l) ? l.Commission : 0.00m);

            return new
            {
                billerId = b.Id,
                billerCode = b.Code,
                billerName = b.Name,
                paymentCount = completed.Count,
                totalAmount = completed.Sum(p => p.Amount),
                feesEarned,
                commissionsPaid,
                failureCount = failures
            };
        }).ToList();

        return Ok(new
        {
            date = targetDate.ToString("yyyy-MM-dd"),
            billers = byBiller,
            totals = new
            {
                paymentCount = byBiller.Sum(x => x.paymentCount),
                totalAmount = byBiller.Sum(x => x.totalAmount),
                feesEarned = byBiller.Sum(x => x.feesEarned),
                commissionsPaid = byBiller.Sum(x => x.commissionsPaid),
                failureCount = byBiller.Sum(x => x.failureCount)
            }
        });
    }

    private static object ToReportBody(ReconciliationReport report, IReadOnlyList<ReconciliationItem> items) => new
    {
        id = report.Id,
        fileId = report.FileId,
        businessDate = report.BusinessDate,
        createdAt = report.CreatedAt,
        items = items.Select(i => new
        {
            id = i.Id,
            paymentId = i.PaymentId,
            reference = i.Reference,
            result = i.Result.ToString(),
            paylinkAmount = i.PaylinkAmount,
            fileAmount = i.FileAmount,
            paylinkState = i.PaylinkState?.ToString(),
            reviewed = i.Reviewed
        })
    };
}
