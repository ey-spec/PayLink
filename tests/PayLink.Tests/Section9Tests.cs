// Logical purpose: Unit and HTTP tests for Section 9 (Support lookup, Reconciliation, Admin daily report).
// Business purpose: Verifies CSV/JSON settlement parsers (Strategy pattern), CairoDay DateOnly bounds,
//                   role-based access control, and 400 Bad Request validation for Section 9 endpoints.

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using PayLink.Api.Infrastructure.Auth;
using PayLink.Api.Infrastructure.Time;
using PayLink.Api.Modules.Accounts.Domain;
using PayLink.Api.Modules.Reconciliation.Application;

public class Section9Tests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;
    private readonly JwtTokenService _tokens = new(new ConfigurationBuilder().Build());

    public Section9Tests(WebApplicationFactory<Program> factory) => _client = factory.CreateClient();

    private HttpRequestMessage Request(HttpMethod method, string url, AccountRole? role, object? body = null)
    {
        var req = new HttpRequestMessage(method, url);
        if (body is not null)
        {
            req.Content = JsonContent.Create(body);
        }

        if (role is not null)
        {
            var token = _tokens.CreateToken(new Account("01000000060", "Tester", role.Value));
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return req;
    }

    [Fact]
    public void CsvSettlementFileParser_parses_valid_csv_and_rejects_malformed_rows()
    {
        var parser = new CsvSettlementFileParser();

        var ok = parser.TryParse("reference,amount,status\nref-1,150.00,paid\nref-2,200.5,paid", out var lines, out var err);
        Assert.True(ok);
        Assert.Null(err);
        Assert.Equal(2, lines.Count);
        Assert.Equal(150.00m, lines[0].Amount);

        var bad = parser.TryParse("ref-1,not-a-number,paid", out _, out var badErr);
        Assert.False(bad);
        Assert.NotNull(badErr);
    }

    [Fact]
    public void JsonSettlementFileParser_parses_valid_json_and_rejects_invalid_json()
    {
        var parser = new JsonSettlementFileParser();

        var ok = parser.TryParse("[{\"reference\":\"ref-1\",\"amount\":99.5,\"status\":\"PAID\"}]", out var lines, out var err);
        Assert.True(ok);
        Assert.Null(err);
        Assert.Single(lines);
        Assert.Equal("paid", lines[0].BillerStatus);

        var bad = parser.TryParse("{not-valid", out _, out var badErr);
        Assert.False(bad);
        Assert.NotNull(badErr);
    }

    [Fact]
    public void CairoDay_BoundsUtc_for_date_spans_24_hours_in_standard_time()
    {
        var (start, end) = CairoDay.BoundsUtc(new DateOnly(2026, 12, 18));

        Assert.Equal(TimeSpan.FromHours(24), end - start);
        Assert.Equal(DateTimeKind.Utc, start.Kind);
    }

    [Fact]
    public async Task Support_and_admin_section9_endpoints_enforce_roles()
    {
        var supportPayUnauth = await _client.SendAsync(Request(HttpMethod.Get, $"/api/v1/support/payments/{Guid.NewGuid()}", null));
        var supportPayAdmin = await _client.SendAsync(Request(HttpMethod.Get, $"/api/v1/support/payments/{Guid.NewGuid()}", AccountRole.Admin));
        var reconCustomer = await _client.SendAsync(Request(HttpMethod.Get, "/api/v1/support/reconciliations", AccountRole.Customer));
        var dailySupport = await _client.SendAsync(Request(HttpMethod.Get, "/api/v1/admin/reports/daily", AccountRole.Support));

        Assert.Equal(HttpStatusCode.Unauthorized, supportPayUnauth.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, supportPayAdmin.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, reconCustomer.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, dailySupport.StatusCode);
    }

    [Fact]
    public async Task Daily_report_with_invalid_date_returns_bad_request()
    {
        var response = await _client.SendAsync(Request(HttpMethod.Get, "/api/v1/admin/reports/daily?date=18-12-2026", AccountRole.Admin));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Reconciliation_with_invalid_period_or_format_returns_bad_request()
    {
        var now = DateTime.UtcNow;
        var badPeriod = await _client.SendAsync(Request(HttpMethod.Post, "/api/v1/support/reconciliations", AccountRole.Support, new
        {
            billerId = Guid.NewGuid(),
            businessDate = "2026-12-18",
            periodFrom = now,
            periodTo = now.AddHours(-1),
            format = "csv",
            content = "ref-1,100.00,paid"
        }));

        var badFormat = await _client.SendAsync(Request(HttpMethod.Post, "/api/v1/support/reconciliations", AccountRole.Support, new
        {
            billerId = Guid.NewGuid(),
            businessDate = "2026-12-18",
            periodFrom = now.AddHours(-2),
            periodTo = now,
            format = "xml",
            content = "<rows/>"
        }));

        Assert.Equal(HttpStatusCode.BadRequest, badPeriod.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, badFormat.StatusCode);
    }
}
