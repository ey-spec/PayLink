// Logical purpose: ASP.NET Core application entry point and dependency injection / HTTP middleware composition root.
// Business purpose: Configures PayLink's PostgreSQL persistence, stateless JWT bearer authentication, role-based
//                   authorization, RFC 7807 Problem Details error responses, controllers, and the /health endpoint.

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PayLink.Api.Infrastructure.Auth;
using PayLink.Api.Infrastructure.Persistence;
using PayLink.Api.Modules.Accounts.Domain;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddProblemDetails(); // Common rule: standardize error responses as Problem Details.
builder.Services.AddHealthChecks();

builder.Services.AddDbContext<PayLinkDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Default")));

// Register authentication, password hashing, and JWT token issuance/validation.
builder.Services.AddSingleton<JwtTokenService>();
builder.Services.AddScoped<IPasswordHasher<Account>, PasswordHasher<Account>>();
builder.Services
    .AddAuthentication(JwtAuthenticationHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, JwtAuthenticationHandler>(
        JwtAuthenticationHandler.SchemeName,
        _ => { });
builder.Services.AddAuthorization();

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHealthChecks("/health");

app.Run();

// Lets the test project reference Program
public partial class Program { }
