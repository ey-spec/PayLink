// Logical purpose: Generates and validates HMAC-SHA256 signed JWT tokens without external NuGet dependencies.
// Business purpose: Encodes an authenticated PayLink user's account ID and role into a stateless bearer token
//                   so every API request can enforce role-based access control (Customer, Agent, Admin, Support).

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using PayLink.Api.Modules.Accounts.Domain;

namespace PayLink.Api.Infrastructure.Auth;

public sealed class JwtTokenService
{
    private readonly byte[] _signingKey;
    private readonly TimeSpan _lifetime;

    public JwtTokenService(IConfiguration configuration)
    {
        // Read signing secret from configuration; fall back to a deterministic dev key only when not configured.
        var secret = configuration["Jwt:SigningKey"]
            ?? "PayLink-Dev-Only-Signing-Key-Change-In-Production-32BytesMin!";
        _signingKey = Encoding.UTF8.GetBytes(secret);

        var minutes = int.TryParse(configuration["Jwt:ExpiryMinutes"], out var parsed) && parsed > 0
            ? parsed
            : 120;
        _lifetime = TimeSpan.FromMinutes(minutes);
    }

    // Issues a signed JWT containing account ID ("sub") and role ("role") in UTC.
    public string CreateToken(Account account)
    {
        var now = DateTimeOffset.UtcNow;
        var headerJson = JsonSerializer.Serialize(new { alg = "HS256", typ = "JWT" });
        var payloadJson = JsonSerializer.Serialize(new
        {
            sub = account.Id.ToString(),
            role = account.Role.ToString(),
            iat = now.ToUnixTimeSeconds(),
            exp = now.Add(_lifetime).ToUnixTimeSeconds()
        });

        var header = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(headerJson));
        var payload = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(payloadJson));
        var signingInput = $"{header}.{payload}";
        var signature = ComputeSignature(signingInput);

        return $"{signingInput}.{signature}";
    }

    // Validates signature and expiration, returning the account ID and role when valid.
    public bool TryValidateToken(string token, out Guid accountId, out string role)
    {
        accountId = Guid.Empty;
        role = string.Empty;

        var parts = token.Split('.');
        if (parts.Length != 3)
        {
            return false;
        }

        var signingInput = $"{parts[0]}.{parts[1]}";
        var expectedSignature = ComputeSignature(signingInput);

        // Constant-time comparison prevents timing attacks against the HMAC signature.
        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(parts[2]),
                Encoding.UTF8.GetBytes(expectedSignature)))
        {
            return false;
        }

        try
        {
            var payloadBytes = WebEncoders.Base64UrlDecode(parts[1]);
            using var doc = JsonDocument.Parse(payloadBytes);
            var root = doc.RootElement;

            if (!root.TryGetProperty("exp", out var expProp) ||
                !expProp.TryGetInt64(out var expUnix) ||
                DateTimeOffset.UtcNow.ToUnixTimeSeconds() >= expUnix)
            {
                return false;
            }

            if (!root.TryGetProperty("sub", out var subProp) ||
                !Guid.TryParse(subProp.GetString(), out accountId))
            {
                return false;
            }

            if (!root.TryGetProperty("role", out var roleProp))
            {
                return false;
            }

            role = roleProp.GetString() ?? string.Empty;
            return !string.IsNullOrWhiteSpace(role);
        }
        catch
        {
            return false;
        }
    }

    private string ComputeSignature(string signingInput)
    {
        using var hmac = new HMACSHA256(_signingKey);
        var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(signingInput));
        return WebEncoders.Base64UrlEncode(hash);
    }
}
