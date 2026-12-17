// Logical purpose: ASP.NET Core controller handling public authentication endpoints (register and login).
// Business purpose: Implements US-01 (self-service Customer registration with a Basic account and empty wallet,
//                   blocking duplicate phones and agent-assisted registration per D-8) and credential login (D-20).

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PayLink.Api.Infrastructure.Auth;
using PayLink.Api.Infrastructure.Persistence;
using PayLink.Api.Modules.Accounts.Domain;

namespace PayLink.Api.Controllers;

[ApiController]
[Route("api/v1/auth")]
public sealed class AuthController : ControllerBase
{
    private readonly PayLinkDbContext _db;
    private readonly IPasswordHasher<Account> _passwordHasher;
    private readonly JwtTokenService _tokenService;

    public AuthController(
        PayLinkDbContext db,
        IPasswordHasher<Account> passwordHasher,
        JwtTokenService tokenService)
    {
        _db = db;
        _passwordHasher = passwordHasher;
        _tokenService = tokenService;
    }

    public sealed record RegisterRequest(string Phone, string Name, string Password);
    public sealed record LoginRequest(string Phone, string Password);

    // POST /api/v1/auth/register (Public)
    [HttpPost("register")]
    [AllowAnonymous]
    public async Task<IActionResult> Register([FromBody] RegisterRequest request, CancellationToken cancellationToken)
    {
        // D-8 / US-01: Agents cannot register customers on their behalf; registration is self-service only.
        if (User.Identity?.IsAuthenticated == true && User.IsInRole(nameof(AccountRole.Agent)))
        {
            return Problem(
                title: "Forbidden",
                detail: "Agents cannot register customers on their behalf.",
                statusCode: StatusCodes.Status403Forbidden);
        }

        var phone = request.Phone?.Trim() ?? string.Empty;
        var name = request.Name?.Trim() ?? string.Empty;
        var password = request.Password ?? string.Empty;

        if (string.IsNullOrWhiteSpace(phone) || string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(password))
        {
            return Problem(
                title: "Invalid registration details",
                detail: "Phone, name, and password are required.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        // US-01: One account per phone number.
        var phoneExists = await _db.Set<Account>()
            .AnyAsync(a => a.Phone == phone, cancellationToken);
        if (phoneExists)
        {
            return Problem(
                title: "Phone already registered",
                detail: "An account with this phone number already exists.",
                statusCode: StatusCodes.Status409Conflict);
        }

        // Create Customer account (starts at Basic level) and its empty wallet (0.00 available, 0.00 held).
        var account = new Account(phone, name, AccountRole.Customer);
        account.SetPasswordHash(_passwordHasher.HashPassword(account, password));

        var wallet = new Wallet(account.Id);

        _db.Add(account);
        _db.Add(wallet);
        await _db.SaveChangesAsync(cancellationToken);

        return Created($"/api/v1/me", new
        {
            id = account.Id,
            phone = account.Phone,
            name = account.Name,
            role = account.Role.ToString(),
            level = account.Level.ToString(),
            wallet = new { available = 0.00m, held = 0.00m }
        });
    }

    // POST /api/v1/auth/login (Public)
    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<IActionResult> Login([FromBody] LoginRequest request, CancellationToken cancellationToken)
    {
        var phone = request.Phone?.Trim() ?? string.Empty;
        var password = request.Password ?? string.Empty;

        if (string.IsNullOrWhiteSpace(phone) || string.IsNullOrWhiteSpace(password))
        {
            return Problem(
                title: "Invalid credentials",
                detail: "Phone and password are required.",
                statusCode: StatusCodes.Status401Unauthorized);
        }

        var account = await _db.Set<Account>()
            .FirstOrDefaultAsync(a => a.Phone == phone, cancellationToken);

        if (account is null || string.IsNullOrEmpty(account.PasswordHash))
        {
            return Problem(
                title: "Invalid credentials",
                detail: "Invalid phone or password.",
                statusCode: StatusCodes.Status401Unauthorized);
        }

        var verification = _passwordHasher.VerifyHashedPassword(account, account.PasswordHash, password);
        if (verification == PasswordVerificationResult.Failed)
        {
            return Problem(
                title: "Invalid credentials",
                detail: "Invalid phone or password.",
                statusCode: StatusCodes.Status401Unauthorized);
        }

        var token = _tokenService.CreateToken(account);
        return Ok(new
        {
            token,
            accountId = account.Id,
            role = account.Role.ToString()
        });
    }
}
