// Logical purpose: The COMMAND pattern for biller status re-queries (FR-13, US-29, D-28).
// Business purpose: Each due re-query becomes a small object (PaymentId, AttemptNo) executed by the
//                   background job. biller_calls.attempt_no records every attempt, "not found" keeps the
//                   payment Unknown with its hold (D-19), and Confirmed/Refused route through PaymentOutcomeService.

using System.Text.Json;
using PayLink.Api.Modules.BillerIntegration.Domain;

namespace PayLink.Api.Modules.BillerIntegration.Application.Commands;

public interface IBillerCommand
{
    Task ExecuteAsync(CancellationToken cancellationToken);
}

public sealed record PendingReQuery(Guid PaymentId, int AttemptNo);

public sealed record ReQueryPaymentSnapshot(
    Guid PaymentId,
    Guid Reference,
    Guid BillerServiceId,
    decimal Amount,
    Guid BillerId,
    string BillerCode,
    int BillerTimeoutSeconds);

public interface IReQueryCommandStore
{
    Task<IReadOnlyList<PendingReQuery>> GetDueReQueriesAsync(DateTime utcNow, CancellationToken cancellationToken);
    Task<ReQueryPaymentSnapshot?> LoadForExecutionAsync(Guid paymentId, int attemptNo, CancellationToken cancellationToken);
    Task RecordBillerCallAsync(BillerCall billerCall, CancellationToken cancellationToken);
    Task CompletePaymentAsync(Guid paymentId, string reason, CancellationToken cancellationToken);
    Task FailPaymentAsync(Guid paymentId, string reason, CancellationToken cancellationToken);
}

public sealed class ReQueryPaymentCommand : IBillerCommand
{
    private readonly IReQueryCommandStore _store;
    private readonly IBillerGatewayFactory _gateways;
    private readonly ILogger<ReQueryPaymentCommand> _logger;

    public Guid PaymentId { get; }
    public int AttemptNo { get; }

    public ReQueryPaymentCommand(
        Guid paymentId,
        int attemptNo,
        IReQueryCommandStore store,
        IBillerGatewayFactory gateways,
        ILogger<ReQueryPaymentCommand> logger)
    {
        if (attemptNo < 2)
        {
            throw new ArgumentOutOfRangeException(nameof(attemptNo), "Re-query attempt number must be at least 2.");
        }

        PaymentId = paymentId;
        AttemptNo = attemptNo;
        _store = store;
        _gateways = gateways;
        _logger = logger;
    }

    public async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        var snapshot = await _store.LoadForExecutionAsync(PaymentId, AttemptNo, cancellationToken);
        if (snapshot is null)
        {
            return;
        }

        var gateway = _gateways.GetFor(snapshot.BillerCode);
        if (gateway is null)
        {
            _logger.LogWarning(
                "Skipping re-query attempt {AttemptNo} for payment {PaymentId}: no gateway registered for biller '{BillerCode}'.",
                AttemptNo, PaymentId, snapshot.BillerCode);
            return;
        }

        var request = new BillerStatusQueryRequest(snapshot.Reference, snapshot.BillerServiceId, snapshot.Amount);
        var rawRequest = JsonSerializer.Serialize(request);

        BillerPayResult result;
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(snapshot.BillerTimeoutSeconds));
            result = await gateway.QueryStatusAsync(request, timeoutCts.Token);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Timeout or network error on re-query is treated as no answer: keep Unknown and keep the hold (D-19, D-31).
            _logger.LogWarning(ex,
                "Re-query attempt {AttemptNo} failed for payment {PaymentId} ({BillerCode}).",
                AttemptNo, PaymentId, snapshot.BillerCode);
            result = BillerPayResult.TimedOut(rawRequest, "No answer from the biller in time.");
        }

        var call = new BillerCall(
            snapshot.PaymentId,
            snapshot.BillerId,
            AttemptNo,
            result.Status,
            string.IsNullOrEmpty(result.RawRequest) ? rawRequest : result.RawRequest,
            result.RawResponse,
            result.BillerReference);

        await _store.RecordBillerCallAsync(call, CancellationToken.None);

        switch (result.Status)
        {
            case BillerCallStatus.Confirmed:
                await _store.CompletePaymentAsync(
                    snapshot.PaymentId,
                    $"Re-query attempt {AttemptNo} confirmed the payment.",
                    CancellationToken.None);
                break;

            case BillerCallStatus.Refused:
                await _store.FailPaymentAsync(
                    snapshot.PaymentId,
                    result.FailureReason ?? $"Re-query attempt {AttemptNo} reported refusal.",
                    CancellationToken.None);
                break;

            default:
                // D-19 & US-29: "not found" / no answer keeps the payment Unknown with the hold in place.
                break;
        }
    }
}
