// Logical purpose: ASP.NET Core controller for Admin runtime configuration, service fee rules, and promotions.
// Business purpose: Implements Section 4 (Fees and settings) — lets Admins view/update operational settings without
//                   redeploying (auditing old/new values), replace per-service fee rules, and manage fee-free promotions.

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PayLink.Api.Infrastructure.Auth;
using PayLink.Api.Infrastructure.Persistence;
using PayLink.Api.Modules.Accounts.Domain;
using PayLink.Api.Modules.Audit.Domain;
using PayLink.Api.Modules.Catalog.Domain;
using PayLink.Api.Modules.Fees.Domain;

namespace PayLink.Api.Controllers;

[ApiController]
[Route("api/v1/admin")]
[Authorize(Roles = nameof(AccountRole.Admin))]
public sealed class FeesAndSettingsController : ControllerBase
{
    private readonly PayLinkDbContext _db;

    // Default operational settings returned when not yet overridden in config_settings.
    private static readonly IReadOnlyDictionary<string, string> DefaultSettings =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["DailyLimitBasic"] = "5000.00",
            ["DailyLimitVerified"] = "30000.00",
            ["BillerTimeoutSeconds"] = "10",
            ["RetryDelaysMinutes"] = "1,5,15",
            ["AgentCommissionRate"] = "0.40",
            ["SettlementSafetyMarginHours"] = "24",
            ["InquiryExpiryMinutes"] = "10",
            ["SinglePaymentMin"] = "5.00",
            ["SinglePaymentMax"] = "10000.00",
            ["VelocityMaxPayments"] = "5",
            ["VelocityWindowSeconds"] = "60",
            ["VelocityBlockMinutes"] = "10"
        };

    public FeesAndSettingsController(PayLinkDbContext db)
    {
        _db = db;
    }

    public sealed record UpdateSettingRequest(string Value);
    public sealed record FeeRuleRequest(string Type, JsonElement Params);
    public sealed record PromotionRequest(Guid BillerId, DateOnly StartDate, DateOnly EndDate);

    // GET /api/v1/admin/settings (Admin)
    [HttpGet("settings")]
    public async Task<IActionResult> GetSettings(CancellationToken cancellationToken)
    {
        var stored = await _db.Set<ConfigSetting>()
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var merged = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

        foreach (var (key, defaultValue) in DefaultSettings)
        {
            merged[key] = new { key, value = defaultValue, updatedAt = (DateTime?)null };
        }

        foreach (var item in stored)
        {
            merged[item.Key] = new { key = item.Key, value = item.Value, updatedAt = (DateTime?)item.UpdatedAt };
        }

        return Ok(merged.Values.OrderBy(v => v.ToString()));
    }

    // PUT /api/v1/admin/settings/{key} (Admin)
    [HttpPut("settings/{key}")]
    public async Task<IActionResult> UpdateSetting(
        string key,
        [FromBody] UpdateSettingRequest request,
        CancellationToken cancellationToken)
    {
        var normalizedKey = key?.Trim() ?? string.Empty;
        var value = request.Value?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(normalizedKey) ||
            string.IsNullOrWhiteSpace(value) ||
            !IsValidSettingValue(normalizedKey, value))
        {
            return Problem(
                title: "Invalid setting",
                detail: $"Setting '{normalizedKey}' has an invalid or empty value.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var existing = await _db.Set<ConfigSetting>()
            .FirstOrDefaultAsync(s => s.Key == normalizedKey, cancellationToken);

        var oldValue = existing?.Value
            ?? (DefaultSettings.TryGetValue(normalizedKey, out var def) ? def : null);

        if (existing is null)
        {
            existing = new ConfigSetting(normalizedKey, value);
            _db.Add(existing);
        }
        else
        {
            existing.UpdateValue(value);
        }

        // US-36: Audit both old and new values whenever an admin changes configuration.
        var audit = new AuditRecord(
            actorId: User.GetAccountId(),
            action: "ConfigSettingUpdated",
            entityType: nameof(ConfigSetting),
            entityId: DeterministicGuid(normalizedKey),
            oldValue: oldValue,
            newValue: value,
            reason: $"Admin updated setting '{normalizedKey}'.");

        _db.Add(audit);
        await _db.SaveChangesAsync(cancellationToken);

        return Ok(new
        {
            key = existing.Key,
            value = existing.Value,
            updatedAt = existing.UpdatedAt
        });
    }

    // PUT /api/v1/admin/services/{id}/fee-rule (Admin)
    [HttpPut("services/{id:guid}/fee-rule")]
    public async Task<IActionResult> PutServiceFeeRule(
        Guid id,
        [FromBody] FeeRuleRequest request,
        CancellationToken cancellationToken)
    {
        var serviceExists = await _db.Set<BillerService>()
            .AnyAsync(s => s.Id == id, cancellationToken);

        if (!serviceExists)
        {
            return Problem(
                title: "Service not found",
                detail: $"Biller service '{id}' was not found.",
                statusCode: StatusCodes.Status404NotFound);
        }

        if (!Enum.TryParse<FeeRuleType>(request.Type, ignoreCase: true, out var ruleType) ||
            request.Params.ValueKind != JsonValueKind.Object)
        {
            return Problem(
                title: "Invalid fee rule",
                detail: "Type must be Fixed, Percentage, or Tiered, and params must be a JSON object.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var paramsJson = request.Params.GetRawText();

        var existing = await _db.Set<FeeRule>()
            .FirstOrDefaultAsync(r => r.BillerServiceId == id, cancellationToken);

        var oldValue = existing is null ? null : $"{existing.Type}:{existing.Params}";

        if (existing is null)
        {
            existing = new FeeRule(id, ruleType, paramsJson);
            _db.Add(existing);
        }
        else
        {
            existing.Update(ruleType, paramsJson);
        }

        var audit = new AuditRecord(
            actorId: User.GetAccountId(),
            action: "FeeRuleUpdated",
            entityType: nameof(FeeRule),
            entityId: existing.Id,
            oldValue: oldValue,
            newValue: $"{existing.Type}:{existing.Params}",
            reason: $"Admin set fee rule for service '{id}'.");

        _db.Add(audit);
        await _db.SaveChangesAsync(cancellationToken);

        return Ok(new
        {
            id = existing.Id,
            billerServiceId = existing.BillerServiceId,
            type = existing.Type.ToString(),
            @params = JsonDocument.Parse(existing.Params).RootElement
        });
    }

    // GET /api/v1/admin/promotions (Admin)
    [HttpGet("promotions")]
    public async Task<IActionResult> GetPromotions(CancellationToken cancellationToken)
    {
        var promotions = await _db.Set<Promotion>()
            .AsNoTracking()
            .OrderByDescending(p => p.StartDate)
            .Select(p => new
            {
                id = p.Id,
                billerId = p.BillerId,
                startDate = p.StartDate,
                endDate = p.EndDate
            })
            .ToListAsync(cancellationToken);

        return Ok(promotions);
    }

    // POST /api/v1/admin/promotions (Admin)
    [HttpPost("promotions")]
    public async Task<IActionResult> CreatePromotion(
        [FromBody] PromotionRequest request,
        CancellationToken cancellationToken)
    {
        if (request.EndDate < request.StartDate)
        {
            return Problem(
                title: "Invalid promotion dates",
                detail: "endDate cannot be before startDate.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var billerExists = await _db.Set<Biller>()
            .AnyAsync(b => b.Id == request.BillerId, cancellationToken);

        if (!billerExists)
        {
            return Problem(
                title: "Biller not found",
                detail: $"Biller '{request.BillerId}' was not found.",
                statusCode: StatusCodes.Status404NotFound);
        }

        var promotion = new Promotion(request.BillerId, request.StartDate, request.EndDate);
        var audit = new AuditRecord(
            actorId: User.GetAccountId(),
            action: "PromotionCreated",
            entityType: nameof(Promotion),
            entityId: promotion.Id,
            oldValue: null,
            newValue: $"{promotion.BillerId}:{promotion.StartDate:yyyy-MM-dd}..{promotion.EndDate:yyyy-MM-dd}",
            reason: "Admin created fee-free promotion period.");

        _db.Add(promotion);
        _db.Add(audit);
        await _db.SaveChangesAsync(cancellationToken);

        return Created($"/api/v1/admin/promotions/{promotion.Id}", new
        {
            id = promotion.Id,
            billerId = promotion.BillerId,
            startDate = promotion.StartDate,
            endDate = promotion.EndDate
        });
    }

    // Validates known numeric/rate/retry settings so bad values are rejected with 400 before persisting.
    private static bool IsValidSettingValue(string key, string value)
    {
        if (key.Equals("DailyLimitBasic", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("DailyLimitVerified", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("SinglePaymentMin", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("SinglePaymentMax", StringComparison.OrdinalIgnoreCase))
        {
            return decimal.TryParse(value, out var amount) && amount > 0m;
        }

        if (key.Equals("AgentCommissionRate", StringComparison.OrdinalIgnoreCase))
        {
            return decimal.TryParse(value, out var rate) && rate >= 0m && rate <= 1m;
        }

        if (key.Equals("BillerTimeoutSeconds", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("SettlementSafetyMarginHours", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("InquiryExpiryMinutes", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("VelocityMaxPayments", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("VelocityWindowSeconds", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("VelocityBlockMinutes", StringComparison.OrdinalIgnoreCase))
        {
            return int.TryParse(value, out var number) && number > 0;
        }

        if (key.Equals("RetryDelaysMinutes", StringComparison.OrdinalIgnoreCase))
        {
            var parts = value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            return parts.Length > 0 && parts.All(p => int.TryParse(p, out var m) && m > 0);
        }

        return value.Length <= 500;
    }

    // Maps string ConfigSetting keys to a stable Guid for AuditRecord.EntityId.
    private static Guid DeterministicGuid(string key)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(key.ToLowerInvariant()));
        return new Guid(hash.AsSpan(0, 16));
    }
}
