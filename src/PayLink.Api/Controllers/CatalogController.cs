// Logical purpose: ASP.NET Core controller exposing public-to-authenticated biller catalog queries and Admin catalog CRUD.
// Business purpose: Implements Section 3 (Biller catalog) — Customers and Agents browse active billers, services,
//                   amount limits, and required input fields; Admins manage billers, services, fields, and active status.

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PayLink.Api.Infrastructure.Auth;
using PayLink.Api.Infrastructure.Persistence;
using PayLink.Api.Modules.Accounts.Domain;
using PayLink.Api.Modules.Audit.Domain;
using PayLink.Api.Modules.Catalog.Domain;

namespace PayLink.Api.Controllers;

[ApiController]
[Route("api/v1")]
[Authorize]
public sealed class CatalogController : ControllerBase
{
    private readonly PayLinkDbContext _db;

    public CatalogController(PayLinkDbContext db)
    {
        _db = db;
    }

    public sealed record BillerRequest(string Code, string Name, string Category);
    public sealed record InputFieldDto(string Name, string Label, string ValidationPattern);
    public sealed record ServiceRequest(
        string Name,
        decimal MinAmount,
        decimal MaxAmount,
        IReadOnlyList<InputFieldDto>? InputFields);
    public sealed record StatusRequest(bool Active);

    // GET /api/v1/billers (Customer, Agent)
    [HttpGet("billers")]
    [Authorize(Roles = $"{nameof(AccountRole.Customer)},{nameof(AccountRole.Agent)}")]
    public async Task<IActionResult> GetActiveBillers(CancellationToken cancellationToken)
    {
        var billers = await _db.Set<Biller>()
            .AsNoTracking()
            .Where(b => b.Active)
            .OrderBy(b => b.Name)
            .ToListAsync(cancellationToken);

        var billerIds = billers.Select(b => b.Id).ToList();

        var services = await _db.Set<BillerService>()
            .AsNoTracking()
            .Where(s => billerIds.Contains(s.BillerId) && s.Active)
            .OrderBy(s => s.Name)
            .ToListAsync(cancellationToken);

        var serviceIds = services.Select(s => s.Id).ToList();

        var fieldsByService = (await _db.Set<InputField>()
            .AsNoTracking()
            .Where(f => serviceIds.Contains(f.BillerServiceId))
            .ToListAsync(cancellationToken))
            .GroupBy(f => f.BillerServiceId)
            .ToDictionary(g => g.Key, g => g.Select(f => new
            {
                id = f.Id,
                name = f.Name,
                label = f.Label,
                validationPattern = f.ValidationPattern
            }).ToList());

        var servicesByBiller = services
            .GroupBy(s => s.BillerId)
            .ToDictionary(g => g.Key, g => g.Select(s => new
            {
                id = s.Id,
                name = s.Name,
                minAmount = s.MinAmount,
                maxAmount = s.MaxAmount,
                inputFields = fieldsByService.TryGetValue(s.Id, out var list) ? list : []
            }).ToList());

        var result = billers.Select(b => new
        {
            id = b.Id,
            code = b.Code,
            name = b.Name,
            category = b.Category.ToString(),
            services = servicesByBiller.TryGetValue(b.Id, out var list) ? list : []
        });

        return Ok(result);
    }

    // GET /api/v1/billers/{id} (Customer, Agent)
    [HttpGet("billers/{id:guid}")]
    [Authorize(Roles = $"{nameof(AccountRole.Customer)},{nameof(AccountRole.Agent)}")]
    public async Task<IActionResult> GetBillerById(Guid id, CancellationToken cancellationToken)
    {
        var biller = await _db.Set<Biller>()
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == id && b.Active, cancellationToken);

        // Disabled or missing billers are hidden from Customers/Agents (404).
        if (biller is null)
        {
            return Problem(
                title: "Biller not found",
                detail: $"Active biller '{id}' was not found.",
                statusCode: StatusCodes.Status404NotFound);
        }

        var services = await _db.Set<BillerService>()
            .AsNoTracking()
            .Where(s => s.BillerId == biller.Id && s.Active)
            .OrderBy(s => s.Name)
            .ToListAsync(cancellationToken);

        var serviceIds = services.Select(s => s.Id).ToList();

        var fieldsByService = (await _db.Set<InputField>()
            .AsNoTracking()
            .Where(f => serviceIds.Contains(f.BillerServiceId))
            .ToListAsync(cancellationToken))
            .GroupBy(f => f.BillerServiceId)
            .ToDictionary(g => g.Key, g => g.Select(f => new
            {
                id = f.Id,
                name = f.Name,
                label = f.Label,
                validationPattern = f.ValidationPattern
            }).ToList());

        return Ok(new
        {
            id = biller.Id,
            code = biller.Code,
            name = biller.Name,
            category = biller.Category.ToString(),
            services = services.Select(s => new
            {
                id = s.Id,
                name = s.Name,
                minAmount = s.MinAmount,
                maxAmount = s.MaxAmount,
                inputFields = fieldsByService.TryGetValue(s.Id, out var list) ? list : []
            })
        });
    }

    // POST /api/v1/admin/billers (Admin)
    [HttpPost("admin/billers")]
    [Authorize(Roles = nameof(AccountRole.Admin))]
    public async Task<IActionResult> CreateBiller(
        [FromBody] BillerRequest request,
        CancellationToken cancellationToken)
    {
        var code = request.Code?.Trim() ?? string.Empty;
        var name = request.Name?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(code) ||
            string.IsNullOrWhiteSpace(name) ||
            !Enum.TryParse<BillerCategory>(request.Category, ignoreCase: true, out var category))
        {
            return Problem(
                title: "Invalid biller details",
                detail: "Code, name, and a valid category (Electricity, Water, Mobile, Internet) are required.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var codeExists = await _db.Set<Biller>()
            .AnyAsync(b => b.Code == code, cancellationToken);

        if (codeExists)
        {
            return Problem(
                title: "Biller code already exists",
                detail: $"A biller with code '{code}' already exists.",
                statusCode: StatusCodes.Status409Conflict);
        }

        var biller = new Biller(code, name, category);
        var audit = new AuditRecord(
            actorId: User.GetAccountId(),
            action: "BillerCreated",
            entityType: nameof(Biller),
            entityId: biller.Id,
            oldValue: null,
            newValue: $"{biller.Code}:{biller.Name}:{biller.Category}",
            reason: "Admin created biller.");

        _db.Add(biller);
        _db.Add(audit);
        await _db.SaveChangesAsync(cancellationToken);

        return Created($"/api/v1/billers/{biller.Id}", new
        {
            id = biller.Id,
            code = biller.Code,
            name = biller.Name,
            category = biller.Category.ToString(),
            active = biller.Active
        });
    }

    // PUT /api/v1/admin/billers/{id} (Admin)
    [HttpPut("admin/billers/{id:guid}")]
    [Authorize(Roles = nameof(AccountRole.Admin))]
    public async Task<IActionResult> UpdateBiller(
        Guid id,
        [FromBody] BillerRequest request,
        CancellationToken cancellationToken)
    {
        var biller = await _db.Set<Biller>()
            .FirstOrDefaultAsync(b => b.Id == id, cancellationToken);

        if (biller is null)
        {
            return Problem(
                title: "Biller not found",
                detail: $"Biller '{id}' was not found.",
                statusCode: StatusCodes.Status404NotFound);
        }

        var code = request.Code?.Trim() ?? string.Empty;
        var name = request.Name?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(code) ||
            string.IsNullOrWhiteSpace(name) ||
            !Enum.TryParse<BillerCategory>(request.Category, ignoreCase: true, out var category))
        {
            return Problem(
                title: "Invalid biller details",
                detail: "Code, name, and a valid category (Electricity, Water, Mobile, Internet) are required.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var duplicateCode = await _db.Set<Biller>()
            .AnyAsync(b => b.Code == code && b.Id != id, cancellationToken);

        if (duplicateCode)
        {
            return Problem(
                title: "Biller code already exists",
                detail: $"Another biller with code '{code}' already exists.",
                statusCode: StatusCodes.Status409Conflict);
        }

        var oldValue = $"{biller.Code}:{biller.Name}:{biller.Category}";
        biller.UpdateDetails(code, name, category);

        var audit = new AuditRecord(
            actorId: User.GetAccountId(),
            action: "BillerUpdated",
            entityType: nameof(Biller),
            entityId: biller.Id,
            oldValue: oldValue,
            newValue: $"{biller.Code}:{biller.Name}:{biller.Category}",
            reason: "Admin updated biller details.");

        _db.Add(audit);
        await _db.SaveChangesAsync(cancellationToken);

        return Ok(new
        {
            id = biller.Id,
            code = biller.Code,
            name = biller.Name,
            category = biller.Category.ToString(),
            active = biller.Active
        });
    }

    // POST /api/v1/admin/billers/{id}/services (Admin)
    [HttpPost("admin/billers/{id:guid}/services")]
    [Authorize(Roles = nameof(AccountRole.Admin))]
    public async Task<IActionResult> CreateService(
        Guid id,
        [FromBody] ServiceRequest request,
        CancellationToken cancellationToken)
    {
        var billerExists = await _db.Set<Biller>()
            .AnyAsync(b => b.Id == id, cancellationToken);

        if (!billerExists)
        {
            return Problem(
                title: "Biller not found",
                detail: $"Biller '{id}' was not found.",
                statusCode: StatusCodes.Status404NotFound);
        }

        var validationError = ValidateServiceRequest(request);
        if (validationError is not null)
        {
            return validationError;
        }

        var service = new BillerService(id, request.Name.Trim(), request.MinAmount, request.MaxAmount);
        var fields = BuildInputFields(service.Id, request.InputFields);

        var audit = new AuditRecord(
            actorId: User.GetAccountId(),
            action: "BillerServiceCreated",
            entityType: nameof(BillerService),
            entityId: service.Id,
            oldValue: null,
            newValue: $"{service.Name} ({service.MinAmount:F2}..{service.MaxAmount:F2})",
            reason: $"Admin added service to biller '{id}'.");

        _db.Add(service);
        _db.AddRange(fields);
        _db.Add(audit);
        await _db.SaveChangesAsync(cancellationToken);

        return Created($"/api/v1/billers/{id}", new
        {
            id = service.Id,
            billerId = service.BillerId,
            name = service.Name,
            minAmount = service.MinAmount,
            maxAmount = service.MaxAmount,
            active = service.Active,
            inputFields = fields.Select(f => new
            {
                id = f.Id,
                name = f.Name,
                label = f.Label,
                validationPattern = f.ValidationPattern
            })
        });
    }

    // PUT /api/v1/admin/services/{id} (Admin)
    [HttpPut("admin/services/{id:guid}")]
    [Authorize(Roles = nameof(AccountRole.Admin))]
    public async Task<IActionResult> UpdateService(
        Guid id,
        [FromBody] ServiceRequest request,
        CancellationToken cancellationToken)
    {
        var service = await _db.Set<BillerService>()
            .FirstOrDefaultAsync(s => s.Id == id, cancellationToken);

        if (service is null)
        {
            return Problem(
                title: "Service not found",
                detail: $"Biller service '{id}' was not found.",
                statusCode: StatusCodes.Status404NotFound);
        }

        var validationError = ValidateServiceRequest(request);
        if (validationError is not null)
        {
            return validationError;
        }

        var oldValue = $"{service.Name} ({service.MinAmount:F2}..{service.MaxAmount:F2})";
        service.Update(request.Name.Trim(), request.MinAmount, request.MaxAmount);

        // Replace existing input fields atomically within the same SaveChangesAsync call.
        var existingFields = await _db.Set<InputField>()
            .Where(f => f.BillerServiceId == service.Id)
            .ToListAsync(cancellationToken);
        _db.RemoveRange(existingFields);

        var newFields = BuildInputFields(service.Id, request.InputFields);
        _db.AddRange(newFields);

        var audit = new AuditRecord(
            actorId: User.GetAccountId(),
            action: "BillerServiceUpdated",
            entityType: nameof(BillerService),
            entityId: service.Id,
            oldValue: oldValue,
            newValue: $"{service.Name} ({service.MinAmount:F2}..{service.MaxAmount:F2})",
            reason: "Admin updated service details and input fields.");

        _db.Add(audit);
        await _db.SaveChangesAsync(cancellationToken);

        return Ok(new
        {
            id = service.Id,
            billerId = service.BillerId,
            name = service.Name,
            minAmount = service.MinAmount,
            maxAmount = service.MaxAmount,
            active = service.Active,
            inputFields = newFields.Select(f => new
            {
                id = f.Id,
                name = f.Name,
                label = f.Label,
                validationPattern = f.ValidationPattern
            })
        });
    }

    // PATCH /api/v1/admin/billers/{id}/status (Admin)
    [HttpPatch("admin/billers/{id:guid}/status")]
    [Authorize(Roles = nameof(AccountRole.Admin))]
    public async Task<IActionResult> SetBillerStatus(
        Guid id,
        [FromBody] StatusRequest request,
        CancellationToken cancellationToken)
    {
        var biller = await _db.Set<Biller>()
            .FirstOrDefaultAsync(b => b.Id == id, cancellationToken);

        if (biller is null)
        {
            return Problem(
                title: "Biller not found",
                detail: $"Biller '{id}' was not found.",
                statusCode: StatusCodes.Status404NotFound);
        }

        var oldActive = biller.Active;
        if (biller.SetActive(request.Active))
        {
            _db.Add(new AuditRecord(
                actorId: User.GetAccountId(),
                action: "BillerStatusChanged",
                entityType: nameof(Biller),
                entityId: biller.Id,
                oldValue: oldActive.ToString(),
                newValue: biller.Active.ToString(),
                reason: $"Admin set biller active={biller.Active}."));

            await _db.SaveChangesAsync(cancellationToken);
        }

        return Ok(new { id = biller.Id, active = biller.Active });
    }

    // PATCH /api/v1/admin/services/{id}/status (Admin)
    [HttpPatch("admin/services/{id:guid}/status")]
    [Authorize(Roles = nameof(AccountRole.Admin))]
    public async Task<IActionResult> SetServiceStatus(
        Guid id,
        [FromBody] StatusRequest request,
        CancellationToken cancellationToken)
    {
        var service = await _db.Set<BillerService>()
            .FirstOrDefaultAsync(s => s.Id == id, cancellationToken);

        if (service is null)
        {
            return Problem(
                title: "Service not found",
                detail: $"Biller service '{id}' was not found.",
                statusCode: StatusCodes.Status404NotFound);
        }

        var oldActive = service.Active;
        if (service.SetActive(request.Active))
        {
            _db.Add(new AuditRecord(
                actorId: User.GetAccountId(),
                action: "BillerServiceStatusChanged",
                entityType: nameof(BillerService),
                entityId: service.Id,
                oldValue: oldActive.ToString(),
                newValue: service.Active.ToString(),
                reason: $"Admin set service active={service.Active}."));

            await _db.SaveChangesAsync(cancellationToken);
        }

        return Ok(new { id = service.Id, active = service.Active });
    }

    // Validates service name, amount precision/bounds (minAmount <= maxAmount), and input field definitions.
    private IActionResult? ValidateServiceRequest(ServiceRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return Problem(
                title: "Invalid service details",
                detail: "Service name is required.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        if (request.MinAmount < 0m ||
            request.MaxAmount <= 0m ||
            decimal.Round(request.MinAmount, 2) != request.MinAmount ||
            decimal.Round(request.MaxAmount, 2) != request.MaxAmount ||
            request.MinAmount > request.MaxAmount)
        {
            return Problem(
                title: "Invalid amount range",
                detail: "minAmount must be >= 0, <= maxAmount, and both must have at most 2 decimal places.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        if (request.InputFields is not null &&
            request.InputFields.Any(f => string.IsNullOrWhiteSpace(f.Name) || string.IsNullOrWhiteSpace(f.Label)))
        {
            return Problem(
                title: "Invalid input field",
                detail: "Each input field must have a non-empty name and label.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        return null;
    }

    private static List<InputField> BuildInputFields(Guid serviceId, IReadOnlyList<InputFieldDto>? fields) =>
        (fields ?? [])
        .Select(f => new InputField(
            serviceId,
            f.Name.Trim(),
            f.Label.Trim(),
            f.ValidationPattern?.Trim() ?? string.Empty))
        .ToList();
}
