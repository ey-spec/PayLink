using Microsoft.EntityFrameworkCore;
using PayLink.Api.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddHealthChecks();
builder.Services.AddDbContext<PayLinkDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Default")));

var app = builder.Build();

app.MapControllers();
app.MapHealthChecks("/health");

app.Run();

// Lets the test project reference Program
public partial class Program { }