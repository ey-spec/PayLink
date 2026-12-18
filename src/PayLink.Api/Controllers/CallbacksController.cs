// Logical purpose: ASP.NET Core controller for Section 8 (Biller callbacks).
// Business purpose: Implements FR-14, US-27, and D-23.
//                   Note (D-23): Callback authentication is deferred; when added, it will use a shared secret header.

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PayLink.Api.Modules.BillerIntegration.Application;

namespace PayLink.Api.Controllers;

[ApiController]
[Route("api/v1/callbacks")]
public sealed class CallbacksController : ControllerBase
{
    private readonly TopUpNetCallbackService _callbacks;

    public CallbacksController(TopUpNetCallbackService callbacks) => _callbacks = callbacks;

    public sealed record TopUpNetCallbackRequest(string? Reference, string? Status);

    // POST /api/v1/callbacks/topupnet (Public, D-23)
    [HttpPost("topupnet")]
    [AllowAnonymous]
    public async Task<IActionResult> TopUpNet(
        [FromBody] TopUpNetCallbackRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _callbacks.HandleTopUpNetAsync(request.Reference, request.Status, cancellationToken);
        return result.Kind switch
        {
            CallbackResultKind.Ok => Ok(new
            {
                reference = result.Reference,
                state = result.State,
                outcome = result.Outcome.ToString()
            }),
            CallbackResultKind.BadRequest => Problem(title: "Invalid callback payload", detail: result.Message, statusCode: StatusCodes.Status400BadRequest),
            CallbackResultKind.NotFound => Problem(title: "Payment reference not found", detail: result.Message, statusCode: StatusCodes.Status404NotFound),
            _ => Problem(title: "Unexpected error", detail: result.Message, statusCode: StatusCodes.Status500InternalServerError)
        };
    }
}
