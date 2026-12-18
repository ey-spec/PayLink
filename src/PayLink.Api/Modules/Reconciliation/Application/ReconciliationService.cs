// Logical purpose: Application service for Section 9 (Daily reconciliation against biller settlement files).
// Business purpose: Implements FR-26, US-33, US-34 (§2.7 case 7), D-11, and US-36.
//   - Parses settlement file via ISettlementFileParser (Strategy pattern).
//   - Idempotent per (billerId, fileHash): uploading the same file twice changes nothing.
//   - Resolves Unknown payments listed as paid -> Completed (via PaymentOutcomeService).
//   - Resolves Unknown payments NOT listed and outside safety margin -> Failed -> Refunded (D-11).
//   - Flags StateConflict (e.g. Failed/Refunded in PayLink but paid in file) and AmountDifferent without changing money.

using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using PayLink.Api.Infrastructure.Persistence;
using PayLink.Api.Modules.Audit.Domain;
using PayLink.Api.Modules.Catalog.Domain;
using PayLink.Api.Modules.Payments.Application;
using PayLink.Api.Modules.Payments.Domain;
using PayLink.Api.Modules.Reconciliation.Domain;

namespace PayLink.Api.Modules.Reconciliation.Application;

public enum ReconciliationResultKind { Created, Ok, BadRequest, NotFound }

public sealed record ReconciliationRunResult(
    ReconciliationResultKind Kind,
    ReconciliationReport? Report = null,
    IReadOnlyList<ReconciliationItem>? Items = null,
    string? Message = null)
{
    public static ReconciliationRunResult Fail(ReconciliationResultKind kind, string detail) =>
        new(kind, Message: detail);
}

public sealed class ReconciliationService
{
    private readonly PayLinkDbContext _db;
    private readonly PaymentOutcomeService _outcomes;
    private readonly IReadOnlyDictionary<string, ISettlementFileParser> _parsers;

    public ReconciliationService(
        PayLinkDbContext db,
        PaymentOutcomeService outcomes,
        IEnumerable<ISettlementFileParser> parsers)
    {
        _db = db;
        _outcomes = outcomes;
        _parsers = parsers.ToDictionary(p => p.Format, StringComparer.OrdinalIgnoreCase);
    }

    public async Task<ReconciliationRunResult> RunAsync(
        Guid supportAccountId,
        Guid billerId,
        DateOnly businessDate,
        DateTime periodFromUtc,
        DateTime periodToUtc,
        string? format,
        string? content,
        CancellationToken cancellationToken)
    {
        if (periodToUtc <= periodFromUtc)
        {
            return ReconciliationRunResult.Fail(ReconciliationResultKind.BadRequest, "'periodTo' must be after 'periodFrom'.");
        }

        var fmt = string.IsNullOrWhiteSpace(format) ? "csv" : format.Trim().ToLowerInvariant();
        if (!_parsers.TryGetValue(fmt, out var parser))
        {
            return ReconciliationRunResult.Fail(ReconciliationResultKind.BadRequest, $"Unsupported settlement file format '{fmt}'.");
        }

        if (string.IsNullOrWhiteSpace(content))
        {
            return ReconciliationRunResult.Fail(ReconciliationResultKind.BadRequest, "Settlement file content is required.");
        }

        if (!parser.TryParse(content, out var parsedLines, out var parseError))
        {
            return ReconciliationRunResult.Fail(ReconciliationResultKind.BadRequest, parseError ?? "Malformed settlement file.");
        }

        var billerExists = await _db.Set<Biller>()
            .AsNoTracking()
            .AnyAsync(b => b.Id == billerId, cancellationToken);
        if (!billerExists)
        {
            return ReconciliationRunResult.Fail(ReconciliationResultKind.NotFound, $"Biller '{billerId}' was not found.");
        }

        var fileHash = ComputeHash(billerId, periodFromUtc, periodToUtc, content.Trim());

        // Idempotency (US-33, paylink-api.md §9): the same file again changes nothing and returns the same report.
        var existingFile = await _db.Set<SettlementFile>()
            .AsNoTracking()
            .FirstOrDefaultAsync(f => f.BillerId == billerId && f.FileHash == fileHash, cancellationToken);

        if (existingFile is not null)
        {
            var existingReport = await _db.Set<ReconciliationReport>()
                .AsNoTracking()
                .FirstAsync(r => r.FileId == existingFile.Id, cancellationToken);
            var existingItems = await _db.Set<ReconciliationItem>()
                .AsNoTracking()
                .Where(i => i.ReportId == existingReport.Id)
                .ToListAsync(cancellationToken);

            return new ReconciliationRunResult(ReconciliationResultKind.Ok, existingReport, existingItems);
        }

        var settings = await PaymentSettings.LoadAsync(_db, cancellationToken);
        var safetyCutoff = periodToUtc.AddMinutes(-settings.SettlementSafetyMarginMinutes);

        var file = new SettlementFile(billerId, businessDate, periodFromUtc, periodToUtc, fileHash, "Processed");
        var report = new ReconciliationReport(file.Id, businessDate);
        _db.Add(file);
        _db.Add(report);

        foreach (var line in parsedLines)
        {
            _db.Add(new SettlementEntry(file.Id, line.Reference, line.Amount, line.BillerStatus));
        }

        await _db.SaveChangesAsync(cancellationToken);

        // Load PayLink payments for this biller in the covered period.
        var serviceIds = await _db.Set<BillerService>()
            .AsNoTracking()
            .Where(s => s.BillerId == billerId)
            .Select(s => s.Id)
            .ToListAsync(cancellationToken);

        var paymentsInPeriod = await _db.Set<Payment>()
            .Where(p => serviceIds.Contains(p.BillerServiceId) && p.CreatedAt >= periodFromUtc && p.CreatedAt <= periodToUtc)
            .ToListAsync(cancellationToken);

        var byRef = paymentsInPeriod.ToDictionary(p => p.Reference.ToString(), StringComparer.OrdinalIgnoreCase);
        var seenPaymentIds = new HashSet<Guid>();
        var items = new List<ReconciliationItem>();

        foreach (var line in parsedLines)
        {
            if (!byRef.TryGetValue(line.Reference, out var payment))
            {
                items.Add(new ReconciliationItem(
                    report.Id,
                    paymentId: null,
                    line.Reference,
                    DifferenceType.MissingInPaylink,
                    paylinkAmount: null,
                    fileAmount: line.Amount,
                    paylinkState: null));
                continue;
            }

            seenPaymentIds.Add(payment.Id);

            if (line.Amount != payment.Amount)
            {
                items.Add(new ReconciliationItem(
                    report.Id,
                    payment.Id,
                    line.Reference,
                    DifferenceType.AmountDifferent,
                    payment.Amount,
                    line.Amount,
                    payment.State));
                continue;
            }

            var isPaidInFile = line.BillerStatus is "paid" or "success" or "completed";

            // US-34 (§2.7 case 7): Failed or Refunded in PayLink but listed as paid -> flag only; never change money.
            if (isPaidInFile && payment.State is PaymentState.Failed or PaymentState.Refunded or PaymentState.Rejected)
            {
                items.Add(new ReconciliationItem(
                    report.Id,
                    payment.Id,
                    line.Reference,
                    DifferenceType.StateConflict,
                    payment.Amount,
                    line.Amount,
                    payment.State));
                continue;
            }

            // US-33 & D-11: Unknown listed as paid -> Completed (fee & commission recorded once).
            if (isPaidInFile && payment.State == PaymentState.Unknown)
            {
                await _outcomes.CompleteAsync(payment, "Confirmed by settlement reconciliation.", cancellationToken);
            }

            items.Add(new ReconciliationItem(
                report.Id,
                payment.Id,
                line.Reference,
                DifferenceType.Matched,
                payment.Amount,
                line.Amount,
                payment.State));
        }

        // Check PayLink payments in period that were NOT in the settlement file.
        foreach (var payment in paymentsInPeriod)
        {
            if (seenPaymentIds.Contains(payment.Id))
            {
                continue;
            }

            // Failed/Refunded/Rejected payments are not expected in a paid settlement file.
            if (payment.State is PaymentState.Failed or PaymentState.Refunded or PaymentState.Rejected)
            {
                continue;
            }

            // D-11 & US-33: Unknown, not listed, and outside the safety margin -> Failed then Refunded.
            // Inside the safety margin -> stays Unknown ("waiting for the next file").
            if (payment.State == PaymentState.Unknown && payment.CreatedAt <= safetyCutoff)
            {
                await _outcomes.FailAsync(payment, "Not listed in settlement file outside safety margin.", cancellationToken);
            }

            items.Add(new ReconciliationItem(
                report.Id,
                payment.Id,
                payment.Reference.ToString(),
                DifferenceType.MissingInFile,
                payment.Amount,
                fileAmount: null,
                payment.State));
        }

        foreach (var item in items)
        {
            _db.Add(item);
        }

        _db.Add(new AuditRecord(
            supportAccountId,
            "ReconciliationRun",
            nameof(ReconciliationReport),
            report.Id,
            null,
            $"Items:{items.Count}",
            $"Reconciled biller {billerId} for {businessDate:yyyy-MM-dd}."));

        await _db.SaveChangesAsync(cancellationToken);

        return new ReconciliationRunResult(ReconciliationResultKind.Created, report, items);
    }

    public async Task<IReadOnlyList<ReconciliationReport>> ListReportsAsync(
        DateOnly? date,
        Guid? billerId,
        CancellationToken cancellationToken)
    {
        var reports = _db.Set<ReconciliationReport>().AsNoTracking();
        if (date is not null)
        {
            reports = reports.Where(r => r.BusinessDate == date.Value);
        }

        if (billerId is not null)
        {
            var fileIds = _db.Set<SettlementFile>()
                .AsNoTracking()
                .Where(f => f.BillerId == billerId.Value)
                .Select(f => f.Id);

            reports = reports.Where(r => fileIds.Contains(r.FileId));
        }

        return await reports
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync(cancellationToken);
    }

    public async Task<(ReconciliationReport Report, IReadOnlyList<ReconciliationItem> Items)?> GetReportAsync(
        Guid reportId,
        CancellationToken cancellationToken)
    {
        var report = await _db.Set<ReconciliationReport>()
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == reportId, cancellationToken);

        if (report is null)
        {
            return null;
        }

        var items = await _db.Set<ReconciliationItem>()
            .AsNoTracking()
            .Where(i => i.ReportId == report.Id)
            .ToListAsync(cancellationToken);

        return (report, items);
    }

    private static string ComputeHash(Guid billerId, DateTime from, DateTime to, string content)
    {
        var raw = $"{billerId:N}|{from:O}|{to:O}|{content}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
    }
}
