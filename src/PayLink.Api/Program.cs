// Logical purpose: ASP.NET Core application entry point and dependency injection / HTTP middleware composition root.
// Business purpose: Configures PayLink's PostgreSQL persistence, stateless JWT bearer authentication, role-based
//                   authorization, RFC 7807 Problem Details error responses, controllers, and the /health endpoint.

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PayLink.Api.Infrastructure.Auth;
using PayLink.Api.Infrastructure.Persistence;
using PayLink.Api.Modules.Accounts.Domain;
using PayLink.Api.Modules.BillerIntegration.Application;
using PayLink.Api.Modules.Fees.Application;
using PayLink.Api.Modules.Accounts.Application;
using PayLink.Api.Modules.Fraud.Application;
using PayLink.Api.Modules.Payments.Application;
using PayLink.Api.Modules.Payments.Application.Events;
using PayLink.Api.Modules.Reconciliation.Application;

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

// Fee Strategy: one registration per fee rule type. FeeCalculator receives all of them.
builder.Services.AddSingleton<IFeeStrategy, FixedFeeStrategy>();
builder.Services.AddSingleton<IFeeStrategy, PercentageFeeStrategy>();
builder.Services.AddSingleton<IFeeStrategy, TieredFeeStrategy>();
builder.Services.AddSingleton<FeeCalculator>();

// Biller Factory. Real adapters get registered here later, one line each.
builder.Services.AddSingleton<IBillerGatewayFactory, BillerGatewayFactory>();

// TEMPORARY: fake adapters for development only. Use the codes you seeded in billers.code. Remove later.
if (builder.Environment.IsDevelopment())
{
    builder.Services.AddSingleton<IBillerGateway>(new FakeBillerGateway("ELECTROCO"));
    builder.Services.AddSingleton<IBillerGateway>(new FakeBillerGateway("AQUACO"));
    builder.Services.AddSingleton<IBillerGateway>(new FakeBillerGateway("TOPUPNET", supportsInquiry: false));
}

// Payments. Scoped, because they use the DbContext.
builder.Services.AddScoped<FeeQuoteService>();
builder.Services.AddScoped<SystemAccountProvider>();
builder.Services.AddScoped<IPaymentEventHandler, LoggingPaymentEventHandler>(); // TEMPORARY, replaced by Notifications
builder.Services.AddScoped<IPaymentEventPublisher, InProcessPaymentEventPublisher>();
builder.Services.AddScoped<PaymentOutcomeService>();
builder.Services.AddScoped<PaymentService>();
builder.Services.AddScoped<RefundService>();
builder.Services.AddScoped<AccountBlockService>();
builder.Services.AddScoped<TopUpNetCallbackService>();
builder.Services.AddSingleton<ISettlementFileParser, CsvSettlementFileParser>();
builder.Services.AddSingleton<ISettlementFileParser, JsonSettlementFileParser>();
builder.Services.AddScoped<ReconciliationService>();

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHealthChecks("/health");

app.Run();

// Lets the test project reference Program
public partial class Program { }
