// Logical purpose: Extension methods on ClaimsPrincipal for reading authenticated user claims safely.
// Business purpose: Provides a single consistent way for controllers to extract the caller's PayLink account ID
//                   from their bearer token without duplicating claim-parsing code.

using System.Security.Claims;

namespace PayLink.Api.Infrastructure.Auth;

public static class ClaimsPrincipalExtensions
{
    public static Guid GetAccountId(this ClaimsPrincipal user)
    {
        var rawId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(rawId, out var accountId))
        {
            throw new UnauthorizedAccessException("Authenticated token is missing a valid account id.");
        }

        return accountId;
    }
}
