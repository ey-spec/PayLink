// Logical purpose: ASP.NET Core controller for POST /api/v1/inquiries (bill inquiry).
// Business purpose: Implements FR-8 / US-13 (§2.2 steps 2 and 3): asks the biller what is owed, adds PayLink's fee,
//                   saves the quote and returns amount, fee and total. NO money moves here.
//                   Patterns used: Factory + Adapter (biller call) and Strategy (fee).

using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PayLink.Api.Infrastructure.Auth;
using PayLink.Api.Infrastructure.Persistence;
using PayLink.Api.Modules.Accounts.Domain;
using PayLink.Api.Modules.BillerIntegration.Application;
using PayLink.Api.Modules.Catalog.Domain;
using PayLink.Api.Modules.Fees.Application;
using PayLink.Api.Modules.Fees.Domain;
using PayLink.Api.Modules.Payments.Domain;

namespace PayLink.Api.Controllers;

[ApiController]
[Route("api/v1")]
[Authorize(Roles = $"{nameof(AccountRole.Customer)},{nameof(AccountRole.Agent)}")]
public sealed class InquiriesController : ControllerBase
{
    private readonly PayLinkDbContext _db;
    private readonly IBillerGatewayFactory _gateways;
    private readonly FeeCalculator _fees;
    private readonly ILogger<InquiriesController> _logger;

    public InquiriesController(
        PayLinkDbContext db,
        IBillerGatewayFactory gateways,
        FeeCalculator fees,
        ILogger<InquiriesController> logger)
    {
        _db = db;
        _gateways = gateways;
        _fees = fees;
        _logger = logger;
    }

    public sealed record InquiryRequest(
        Guid ServiceId,
        Dictionary<string, string>? InputValues,
        string? CustomerPhone);

    // POST /api/v1/inquiries (Customer, Agent)
    [HttpPost("inquiries")]
    public async Task<IActionResult> CreateInquiry(
        [FromBody] InquiryRequest request,
        CancellationToken cancellationToken)
    {
        var accountId = User.GetAccountId();

        // 1. An agent must say which customer the bill is for (D-6, D-7).
        //    The schema has no column for it, so it is only validated here. The payment step records the customer.
        if (User.IsInRole(nameof(AccountRole.Agent)))
        {
            var phone = request.CustomerPhone?.Trim() ?? string.Empty;
            if (phone.Length == 0)
            {
                return Problem(
                    title: "Customer phone required",
                    detail: "An agent must provide customerPhone.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            var customerExists = await _db.Set<Account>()
                .AnyAsync(a => a.Phone == phone && a.Role == AccountRole.Customer, cancellationToken);
            if (!customerExists)
            {
                return Problem(
                    title: "Customer not found",
                    detail: $"No customer account was found for phone '{phone}'.",
                    statusCode: StatusCodes.Status404NotFound);
            }
        }

        // 2. The service and its biller must both exist and be active (disabled ones are hidden, like the catalog).
        var service = await _db.Set<BillerService>()
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == request.ServiceId && s.Active, cancellationToken);
        var biller = service is null
            ? null
            : await _db.Set<Biller>()
                .AsNoTracking()
                .FirstOrDefaultAsync(b => b.Id == service.BillerId && b.Active, cancellationToken);

        if (service is null || biller is null)
        {
            return Problem(
                title: "Service not found",
                detail: $"Active service '{request.ServiceId}' was not found.",
                statusCode: StatusCodes.Status404NotFound);
        }

        // 3. Check the required input fields (meter number, phone number...) against their patterns.
        //    Only declared fields are kept, so junk keys never reach the biller or the database.
        var fields = await _db.Set<InputField>()
            .AsNoTracking()
            .Where(f => f.BillerServiceId == service.Id)
            .ToListAsync(cancellationToken);

        var supplied = request.InputValues ?? new Dictionary<string, string>();
        var cleaned = new Dictionary<string, string>();
        foreach (var field in fields)
        {
            supplied.TryGetValue(field.Name, out var raw);
            var value = raw?.Trim() ?? string.Empty;

            if (value.Length == 0 || !MatchesPattern(value, field.ValidationPattern))
            {
                return Problem(
                    title: "Invalid input",
                    detail: $"'{field.Label}' is missing or invalid.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            cleaned[field.Name] = value;
        }

        // 4. FACTORY: get the adapter for this biller. This controller never names ElectroCo or AquaCo.
        var gateway = _gateways.GetFor(biller.Code);
        if (gateway is null)
        {
            return Problem(
                title: "Biller not integrated",
                detail: $"No integration is registered for biller '{biller.Code}'.",
                statusCode: StatusCodes.Status501NotImplemented);
        }

        // Billers with no bill (TopUpNet, NetCo): the customer enters the amount. Pending D-21.
        if (!gateway.SupportsInquiry)
        {
            return Problem(
                title: "No bill inquiry for this service",
                detail: "This service has no bill to look up. Enter the amount when paying (pending D-21).",
                statusCode: StatusCodes.Status400BadRequest);
        }

        // 5. ADAPTER: ask the biller. Any failure or timeout becomes 502 (US-13: no payment is created).
        BillerInquiryResult result;
        try
        {
            result = await gateway.InquireAsync(
                new BillerInquiryRequest(service.Id, cleaned),
                cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Biller {Biller} inquiry failed.", biller.Code);
            return Problem(
                title: "Biller unavailable",
                detail: "The biller could not be reached. Please try again later.",
                statusCode: StatusCodes.Status502BadGateway);
        }

        if (!result.Success)
        {
            return Problem(
                title: "Biller refused the inquiry",
                detail: result.ErrorReason ?? "The biller returned an error.",
                statusCode: StatusCodes.Status502BadGateway);
        }

        // 6. STRATEGY: calculate the fee from the service's fee rule (FR-16).
        var rule = await _db.Set<FeeRule>()
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.BillerServiceId == service.Id, cancellationToken);
        if (rule is null)
        {
            return Problem(
                title: "Fee rule missing",
                detail: "No fee rule is configured for this service.",
                statusCode: StatusCodes.Status422UnprocessableEntity);
        }

        // A promotion is active if today's date IN CAIRO falls inside its period (D-13, US-12).
        var cairo = TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, cairo));
        var promotionActive = await _db.Set<Promotion>()
            .AnyAsync(p => p.BillerId == biller.Id && p.StartDate <= today && p.EndDate >= today, cancellationToken);

        var fee = _fees.Calculate(rule, result.BillAmount, promotionActive);

        // 7. Save the quote. The payment will later use exactly these numbers (US-13).
        //    Expiry length is configurable, default 10 minutes. Pending D-21.
        var setting = await _db.Set<ConfigSetting>()
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Key == "InquiryExpiryMinutes", cancellationToken);
        var minutes = int.TryParse(setting?.Value, out var parsed) && parsed > 0 ? parsed : 10;

        var inquiry = new BillInquiry(
            service.Id,
            accountId,
            JsonSerializer.Serialize(cleaned),
            result.BillAmount,
            fee,
            DateTime.UtcNow.AddMinutes(minutes));

        _db.Add(inquiry);
        await _db.SaveChangesAsync(cancellationToken);

        // No money moved, so no ledger entry and no audit record (US-36 covers money and admin actions).
        return Ok(new
        {
            inquiryId = inquiry.Id,
            billAmount = inquiry.BillAmount,
            fee = inquiry.Fee,
            total = inquiry.Total
        });
    }

    // Admin-supplied regex: a time limit stops a bad pattern from hanging the server, and a broken pattern counts as invalid.
    private static bool MatchesPattern(string value, string pattern)
    {
        if (string.IsNullOrEmpty(pattern))
        {
            return true;
        }

        try
        {
            return Regex.IsMatch(value, pattern, RegexOptions.None, TimeSpan.FromMilliseconds(100));
        }
        catch (Exception ex) when (ex is RegexMatchTimeoutException or ArgumentException)
        {
            return false;
        }
    }
}