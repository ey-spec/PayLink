// Logical purpose: ASP.NET Core controller for POST /api/v1/payments and GET /api/v1/payments/{id}.
// Business purpose: Implements FR-9, FR-10, FR-11, FR-12 (§2.2). It stays THIN: it reads the request and maps the
//                   result to HTTP. All the logic and the patterns live in PaymentService.
//                   201 = new payment, 200 = repeat of the same Idempotency-Key.

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PayLink.Api.Infrastructure.Auth;
using PayLink.Api.Infrastructure.Persistence;
using PayLink.Api.Modules.Accounts.Domain;
using PayLink.Api.Modules.Payments.Application;
using PayLink.Api.Modules.Payments.Domain;

namespace PayLink.Api.Controllers;

[ApiController]
[Route("api/v1")]
[Authorize(Roles = $"{nameof(AccountRole.Customer)},{nameof(AccountRole.Agent)}")]
public sealed class PaymentsController : ControllerBase
{
    private readonly PaymentService _payments;
    private readonly PayLinkDbContext _db;

    public PaymentsController(PaymentService payments, PayLinkDbContext db)
    {
        _payments = payments;
        _db = db;
    }

    public sealed record PaymentRequest(
        Guid? InquiryId,
        Guid? ServiceId,
        decimal? Amount,
        string? CustomerPhone,
        Dictionary<string, string>? InputValues);

    // POST /api/v1/payments (Customer, Agent)
    [HttpPost("payments")]
    public async Task<IActionResult> Pay(
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromBody] PaymentRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _payments.PayAsync(
            new PayCommand(
                User.GetAccountId(),
                User.IsInRole(nameof(AccountRole.Agent)),
                idempotencyKey,
                request.InquiryId,
                request.ServiceId,
                request.Amount,
                request.CustomerPhone,
                request.InputValues),
            cancellationToken);

        return result.Kind switch
        {
            PayResultKind.Created => Created($"/api/v1/payments/{result.Payment!.Id}", ToBody(result.Payment, result.Reason)),
            PayResultKind.Repeated => Ok(ToBody(result.Payment!, result.Reason)),
            PayResultKind.BadRequest => Problem(title: "Invalid payment request", detail: result.Reason, statusCode: StatusCodes.Status400BadRequest),
            PayResultKind.NotFound => Problem(title: "Not found", detail: result.Reason, statusCode: StatusCodes.Status404NotFound),
            PayResultKind.Conflict => Problem(title: "Conflict", detail: result.Reason, statusCode: StatusCodes.Status409Conflict),
            PayResultKind.Unprocessable => Problem(title: "Cannot process payment", detail: result.Reason, statusCode: StatusCodes.Status422UnprocessableEntity),
            _ => Problem(title: "Biller not integrated", detail: result.Reason, statusCode: StatusCodes.Status501NotImplemented)
        };
    }

    // GET /api/v1/payments/{id} (the customer, or the agent who made it)
    [HttpGet("payments/{id:guid}")]
    public async Task<IActionResult> GetPayment(Guid id, CancellationToken cancellationToken)
    {
        var me = User.GetAccountId();

        // Anyone else gets the SAME 404, so nobody can find out which ids exist.
        var payment = await _db.Set<Payment>()
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == id && (p.CustomerId == me || p.AgentId == me), cancellationToken);

        if (payment is null)
        {
            return Problem(title: "Payment not found", detail: $"Payment '{id}' was not found.", statusCode: StatusCodes.Status404NotFound);
        }

        var reason = await _payments.LatestReasonAsync(payment.Id, cancellationToken);
        return Ok(ToBody(payment, reason));
    }

    private static object ToBody(Payment payment, string? reason) => new
    {
        id = payment.Id,
        reference = payment.Reference,
        state = payment.State.ToString(),
        reason,
        amount = payment.Amount,
        fee = payment.Fee,
        total = payment.Total,
        createdAt = payment.CreatedAt
    };
}