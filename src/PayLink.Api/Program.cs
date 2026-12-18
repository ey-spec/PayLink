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
using PayLink.Api.Modules.BillerIntegration.Application.Adapters;
using PayLink.Api.Modules.BillerIntegration.Application.Commands;
using PayLink.Api.Modules.Fees.Application;
using PayLink.Api.Modules.Accounts.Application;
using PayLink.Api.Modules.Fraud.Application;
using PayLink.Api.Modules.Notifications.Application;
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

// Biller Factory + Adapters (each adapter gets its own typed HttpClient so BaseAddresses don't collide).
builder.Services.AddScoped<IBillerGatewayFactory, BillerGatewayFactory>();
builder.Services.AddHttpClient<ElectroCoGateway>(client =>
    client.BaseAddress = new Uri(builder.Configuration["Billers:ElectroCo:BaseUrl"] ?? "http://localhost:8081"));
builder.Services.AddScoped<IBillerGateway>(sp => sp.GetRequiredService<ElectroCoGateway>());
builder.Services.AddHttpClient<ElectroCoV2Gateway>(client =>
    client.BaseAddress = new Uri(builder.Configuration["Billers:ElectroCoV2:BaseUrl"] ?? "http://localhost:8081"));
builder.Services.AddScoped<IBillerGateway>(sp => sp.GetRequiredService<ElectroCoV2Gateway>());
builder.Services.AddHttpClient<AquaCoGateway>(client =>
    client.BaseAddress = new Uri(builder.Configuration["Billers:AquaCo:BaseUrl"] ?? "http://localhost:8082"));
builder.Services.AddScoped<IBillerGateway>(sp => sp.GetRequiredService<AquaCoGateway>());
builder.Services.AddHttpClient<TopUpNetGateway>(client =>
    client.BaseAddress = new Uri(builder.Configuration["Billers:TopUpNet:BaseUrl"] ?? "http://localhost:8083"));
builder.Services.AddScoped<IBillerGateway>(sp => sp.GetRequiredService<TopUpNetGateway>());

// Payments. Scoped, because they use the DbContext.
builder.Services.AddScoped<FeeQuoteService>();
builder.Services.AddScoped<SystemAccountProvider>();
builder.Services.AddSingleton<INotificationSender, LoggingSmsSender>();
builder.Services.AddSingleton<INotificationSender, LoggingPushSender>();
builder.Services.AddScoped<INotificationStore, EfNotificationStore>();
builder.Services.AddScoped<NotificationDispatcher>();
builder.Services.AddScoped<IPaymentEventHandler, PaymentNotificationHandler>();
builder.Services.AddScoped<IPaymentEventPublisher, InProcessPaymentEventPublisher>();
builder.Services.AddScoped<PaymentOutcomeService>();
builder.Services.AddScoped<PaymentService>();
builder.Services.AddScoped<RefundService>();
builder.Services.AddScoped<AccountBlockService>();
builder.Services.AddScoped<TopUpNetCallbackService>();
builder.Services.AddScoped<IReQueryCommandStore, EfReQueryCommandStore>();
builder.Services.AddHostedService<UnknownPaymentReQueryJob>();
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
