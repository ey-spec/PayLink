// Logical purpose: ASP.NET Core controller for Section 7 (Account blocks).
// Business purpose: Implements FR-21, US-24, and D-10. Stays thin by delegating queries,
//                   block creation/lifting, and audit logging to AccountBlockService.

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PayLink.Api.Infrastructure.Auth;
using PayLink.Api.Modules.Accounts.Domain;
using PayLink.Api.Modules.Fraud.Application;
using PayLink.Api.Modules.Fraud.Domain;

namespace PayLink.Api.Controllers;

[ApiController]
[Route("api/v1/support/accounts")]
[Authorize(Roles = nameof(AccountRole.Support))]
public sealed class AccountBlocksController : ControllerBase
{
    private readonly AccountBlockService _blocks;

    public AccountBlocksController(AccountBlockService blocks) => _blocks = blocks;

    public sealed record BlockReasonRequest(string? Reason);

    // GET /api/v1/support/accounts?phone (Support)
    [HttpGet]
    public async Task<IActionResult> FindAccount([FromQuery] string? phone, CancellationToken cancellationToken)
    {
        var result = await _blocks.FindByPhoneAsync(phone, cancellationToken);
        return result.Kind switch
        {
            AccountBlockResultKind.Ok => Ok(new
            {
                id = result.AccountInfo!.Account.Id,
                name = result.AccountInfo.Account.Name,
                phone = result.AccountInfo.Account.Phone,
                role = result.AccountInfo.Account.Role.ToString(),
                level = result.AccountInfo.Account.Level.ToString(),
                activeBlocks = result.AccountInfo.ActiveBlocks.Select(ToBlockBody)
            }),
            AccountBlockResultKind.BadRequest => Problem(title: "Invalid request", detail: result.Message, statusCode: StatusCodes.Status400BadRequest),
            AccountBlockResultKind.NotFound => Problem(title: "Account not found", detail: result.Message, statusCode: StatusCodes.Status404NotFound),
            _ => Problem(title: "Unexpected error", detail: result.Message, statusCode: StatusCodes.Status500InternalServerError)
        };
    }

    // POST /api/v1/support/accounts/{id}/blocks (Support)
    [HttpPost("{id:guid}/blocks")]
    public async Task<IActionResult> AddBlock(
        Guid id,
        [FromBody] BlockReasonRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _blocks.AddSupportBlockAsync(User.GetAccountId(), id, request.Reason, cancellationToken);
        return result.Kind switch
        {
            AccountBlockResultKind.Created => Created($"/api/v1/support/accounts/{id}/blocks/{result.Block!.Id}", ToBlockBody(result.Block)),
            AccountBlockResultKind.BadRequest => Problem(title: "Invalid block request", detail: result.Message, statusCode: StatusCodes.Status400BadRequest),
            AccountBlockResultKind.NotFound => Problem(title: "Account not found", detail: result.Message, statusCode: StatusCodes.Status404NotFound),
            _ => Problem(title: "Unexpected error", detail: result.Message, statusCode: StatusCodes.Status500InternalServerError)
        };
    }

    // DELETE /api/v1/support/accounts/{id}/blocks (Support)
    [HttpDelete("{id:guid}/blocks")]
    public async Task<IActionResult> LiftBlocks(
        Guid id,
        [FromBody] BlockReasonRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _blocks.LiftAllActiveBlocksAsync(User.GetAccountId(), id, request.Reason, cancellationToken);
        return result.Kind switch
        {
            AccountBlockResultKind.Ok => Ok(new
            {
                accountId = id,
                liftedCount = result.LiftedBlocks!.Count,
                liftedBlocks = result.LiftedBlocks.Select(ToBlockBody)
            }),
            AccountBlockResultKind.BadRequest => Problem(title: "Invalid unblock request", detail: result.Message, statusCode: StatusCodes.Status400BadRequest),
            AccountBlockResultKind.NotFound => Problem(title: "Account not found", detail: result.Message, statusCode: StatusCodes.Status404NotFound),
            _ => Problem(title: "Unexpected error", detail: result.Message, statusCode: StatusCodes.Status500InternalServerError)
        };
    }

    private static object ToBlockBody(AccountBlock b) => new
    {
        id = b.Id,
        accountId = b.AccountId,
        type = b.Type.ToString(),
        reason = b.Reason,
        blockedBy = b.BlockedBy,
        blockedAt = b.BlockedAt,
        until = b.Until,
        liftedBy = b.LiftedBy,
        liftedAt = b.LiftedAt
    };
}
