// Logical purpose: ASP.NET Core controller for Section 6 (Refunds of completed payments).
// Business purpose: Implements FR-27, US-37, and D-18. Stays thin by delegating all rules,
//                   locking, ledger movements, and audit logging to RefundService.

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PayLink.Api.Infrastructure.Auth;
using PayLink.Api.Modules.Accounts.Domain;
using PayLink.Api.Modules.Payments.Application;
using PayLink.Api.Modules.Payments.Domain;

namespace PayLink.Api.Controllers;

[ApiController]
[Route("api/v1")]
public sealed class RefundsController : ControllerBase
{
    private readonly RefundService _refunds;

    public RefundsController(RefundService refunds) => _refunds = refunds;

    public sealed record RefundReasonRequest(string? Reason);

    // POST /api/v1/payments/{id}/refund-requests (Customer)
    [HttpPost("payments/{id:guid}/refund-requests")]
    [Authorize(Roles = nameof(AccountRole.Customer))]
    public async Task<IActionResult> CreateRefundRequest(
        Guid id,
        [FromBody] RefundReasonRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _refunds.CreateRequestAsync(
            User.GetAccountId(),
            id,
            request.Reason,
            cancellationToken);

        return MapResult(result, createdLocation: $"/api/v1/support/refund-requests/{result.Request?.Id}");
    }

    // GET /api/v1/support/refund-requests?status (Support)
    [HttpGet("support/refund-requests")]
    [Authorize(Roles = nameof(AccountRole.Support))]
    public async Task<IActionResult> ListRefundRequests(
        [FromQuery] string? status,
        CancellationToken cancellationToken)
    {
        RefundRequestStatus? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<RefundRequestStatus>(status.Trim(), ignoreCase: true, out var s))
            {
                return Problem(
                    title: "Invalid status filter",
                    detail: $"Status '{status}' is not valid. Use Pending, Approved, or Rejected.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            parsedStatus = s;
        }

        var items = await _refunds.ListAsync(parsedStatus, cancellationToken);
        return Ok(items.Select(r => ToBody(r, decisionReason: null)));
    }

    // POST /api/v1/support/refund-requests/{id}/approve (Support)
    [HttpPost("support/refund-requests/{id:guid}/approve")]
    [Authorize(Roles = nameof(AccountRole.Support))]
    public async Task<IActionResult> ApproveRefundRequest(Guid id, CancellationToken cancellationToken)
    {
        var result = await _refunds.ApproveAsync(User.GetAccountId(), id, cancellationToken);
        return MapResult(result);
    }

    // POST /api/v1/support/refund-requests/{id}/reject (Support)
    [HttpPost("support/refund-requests/{id:guid}/reject")]
    [Authorize(Roles = nameof(AccountRole.Support))]
    public async Task<IActionResult> RejectRefundRequest(
        Guid id,
        [FromBody] RefundReasonRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _refunds.RejectAsync(User.GetAccountId(), id, request.Reason, cancellationToken);
        return MapResult(result);
    }

    private IActionResult MapResult(RefundResult result, string? createdLocation = null) => result.Kind switch
    {
        RefundResultKind.Created => Created(createdLocation!, ToBody(result.Request!, result.DecisionReason)),
        RefundResultKind.Ok => Ok(ToBody(result.Request!, result.DecisionReason)),
        RefundResultKind.BadRequest => Problem(title: "Invalid refund request", detail: result.Message, statusCode: StatusCodes.Status400BadRequest),
        RefundResultKind.NotFound => Problem(title: "Not found", detail: result.Message, statusCode: StatusCodes.Status404NotFound),
        RefundResultKind.Conflict => Problem(title: "Conflict", detail: result.Message, statusCode: StatusCodes.Status409Conflict),
        _ => Problem(title: "Unexpected error", detail: result.Message, statusCode: StatusCodes.Status500InternalServerError)
    };

    private static object ToBody(RefundRequest r, string? decisionReason) => new
    {
        id = r.Id,
        paymentId = r.PaymentId,
        requestedBy = r.RequestedBy,
        decidedBy = r.DecidedBy,
        amount = r.Amount,
        reason = r.Reason,
        decisionReason,
        status = r.Status.ToString(),
        createdAt = r.CreatedAt,
        decidedAt = r.DecidedAt
    };
}
