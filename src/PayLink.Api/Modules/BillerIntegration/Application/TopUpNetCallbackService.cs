// Logical purpose: Application service for Section 8 (TopUpNet asynchronous biller callback).
// Business purpose: Implements FR-14, US-27 (§2.7 case 6), D-9, and D-23.
//   - Logs EVERY callback in biller_callbacks (Processed, DuplicateIgnored, or UnknownReference).
//   - Uses PaymentOutcomeService, which relies on the State pattern (D-23) + row lock (D-33) + DB unique
//     constraint (D-9) so duplicate or final-state callbacks never double-charge or double-credit commission.

using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PayLink.Api.Infrastructure.Persistence;
using PayLink.Api.Modules.BillerIntegration.Domain;
using PayLink.Api.Modules.Payments.Application;
using PayLink.Api.Modules.Payments.Domain;

namespace PayLink.Api.Modules.BillerIntegration.Application;

public enum CallbackResultKind { Ok, BadRequest, NotFound }

public sealed record CallbackResult(
    CallbackResultKind Kind,
    string? Reference = null,
    string? State = null,
    CallbackOutcome? Outcome = null,
    string? Message = null)
{
    public static CallbackResult Fail(CallbackResultKind kind, string detail) =>
        new(kind, Message: detail);
}

public sealed class TopUpNetCallbackService
{
    private readonly PayLinkDbContext _db;
    private readonly PaymentOutcomeService _outcomes;
    private readonly ILogger<TopUpNetCallbackService> _logger;

    public TopUpNetCallbackService(
        PayLinkDbContext db,
        PaymentOutcomeService outcomes,
        ILogger<TopUpNetCallbackService> logger)
    {
        _db = db;
        _outcomes = outcomes;
        _logger = logger;
    }

    public async Task<CallbackResult> HandleTopUpNetAsync(
        string? reference,
        string? status,
        CancellationToken cancellationToken)
    {
        var rawRef = reference?.Trim() ?? string.Empty;
        var normalizedStatus = status?.Trim().ToLowerInvariant() ?? string.Empty;

        if (normalizedStatus is not ("success" or "failed"))
        {
            return CallbackResult.Fail(
                CallbackResultKind.BadRequest,
                "Callback 'status' must be either 'success' or 'failed'.");
        }

        var payload = JsonSerializer.Serialize(new { reference = rawRef, status = normalizedStatus });

        // Unknown or malformed reference -> log as UnknownReference and return 404 (US-27, paylink-api.md §8).
        if (!Guid.TryParse(rawRef, out var parsedRef))
        {
            await LogCallbackAsync(null, rawRef, payload, CallbackOutcome.UnknownReference, cancellationToken);
            _logger.LogWarning("TopUpNet callback received with invalid reference '{Reference}'.", rawRef);
            return CallbackResult.Fail(CallbackResultKind.NotFound, $"Payment reference '{rawRef}' was not found.");
        }

        var payment = await _db.Set<Payment>()
            .FirstOrDefaultAsync(p => p.Reference == parsedRef, cancellationToken);

        if (payment is null)
        {
            await LogCallbackAsync(null, rawRef, payload, CallbackOutcome.UnknownReference, cancellationToken);
            _logger.LogWarning("TopUpNet callback received for unknown reference '{Reference}'.", rawRef);
            return CallbackResult.Fail(CallbackResultKind.NotFound, $"Payment reference '{rawRef}' was not found.");
        }

        try
        {
            // State pattern (D-23) + row lock (D-33) inside PaymentOutcomeService:
            // SentToBiller or Unknown -> Completed (on success) or Failed -> Refunded (on failed).
            // Any final state throws InvalidPaymentTransitionException.
            if (normalizedStatus == "success")
            {
                await _outcomes.CompleteAsync(payment, "TopUpNet callback confirmed payment.", cancellationToken);
            }
            else
            {
                await _outcomes.FailAsync(payment, "TopUpNet callback reported payment failure.", cancellationToken);
            }

            await LogCallbackAsync(payment.Id, rawRef, payload, CallbackOutcome.Processed, cancellationToken);
            return new CallbackResult(
                CallbackResultKind.Ok,
                Reference: rawRef,
                State: payment.State.ToString(),
                Outcome: CallbackOutcome.Processed);
        }
        catch (InvalidPaymentTransitionException)
        {
            // D-9 & US-27 (§2.7 case 6): Duplicate or final-state callback is ignored, logged, and returns 200 OK.
            await LogCallbackAsync(payment.Id, rawRef, payload, CallbackOutcome.DuplicateIgnored, cancellationToken);
            _logger.LogInformation(
                "Ignored duplicate/final-state TopUpNet callback '{Status}' for payment {PaymentId} (state: {State}).",
                normalizedStatus, payment.Id, payment.State);

            return new CallbackResult(
                CallbackResultKind.Ok,
                Reference: rawRef,
                State: payment.State.ToString(),
                Outcome: CallbackOutcome.DuplicateIgnored);
        }
    }

    private async Task LogCallbackAsync(
        Guid? paymentId,
        string reference,
        string payload,
        CallbackOutcome outcome,
        CancellationToken cancellationToken)
    {
        _db.Add(new BillerCallback(paymentId, reference, payload, outcome));
        await _db.SaveChangesAsync(cancellationToken);
    }
}
