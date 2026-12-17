// Logical purpose: Automated unit and HTTP authorization tests for Biller Catalog and Fees & Settings.
// Business purpose: Verifies role-based access control (Admin-only vs Customer/Agent) and domain state mutations
//                   for Billers, BillerServices, FeeRules, and ConfigSettings without requiring a live database.

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using PayLink.Api.Infrastructure.Auth;
using PayLink.Api.Modules.Accounts.Domain;
using PayLink.Api.Modules.Catalog.Domain;
using PayLink.Api.Modules.Fees.Domain;

public class CatalogAndFeesTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;
    private readonly JwtTokenService _tokenService;

    public CatalogAndFeesTests(WebApplicationFactory<Program> factory)
    {
        _client = factory.CreateClient();
        _tokenService = new JwtTokenService(new ConfigurationBuilder().Build());
    }

    [Fact]
    public void Biller_and_service_domain_mutations_work()
    {
        var biller = new Biller("ELEC1", "Cairo Electricity", BillerCategory.Electricity);
        biller.UpdateDetails("ELEC2", "Giza Electricity", BillerCategory.Electricity);
        Assert.Equal("ELEC2", biller.Code);
        Assert.True(biller.SetActive(false));
        Assert.False(biller.SetActive(false));

        var service = new BillerService(biller.Id, "Monthly Bill", 10.00m, 5000.00m);
        service.Update("Postpaid Bill", 20.00m, 10000.00m);
        Assert.Equal("Postpaid Bill", service.Name);
        Assert.Equal(20.00m, service.MinAmount);
        Assert.True(service.SetActive(false));
        Assert.False(service.SetActive(false));
    }

    [Fact]
    public void FeeRule_and_ConfigSetting_domain_mutations_work()
    {
        var rule = new FeeRule(Guid.NewGuid(), FeeRuleType.Fixed, "{\"fixed\":2.50}");
        rule.Update(FeeRuleType.Percentage, "{\"rate\":0.02}");
        Assert.Equal(FeeRuleType.Percentage, rule.Type);

        var setting = new ConfigSetting("DailyLimitBasic", "5000.00");
        setting.UpdateValue("7500.00");
        Assert.Equal("7500.00", setting.Value);
    }

    [Theory]
    [InlineData("/api/v1/billers")]
    [InlineData("/api/v1/admin/settings")]
    [InlineData("/api/v1/admin/promotions")]
    public async Task Catalog_and_fees_endpoints_require_authentication(string path)
    {
        var response = await _client.GetAsync(path);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("/api/v1/admin/settings")]
    [InlineData("/api/v1/admin/promotions")]
    public async Task Customer_cannot_access_admin_fees_or_settings(string path)
    {
        var customer = new Account("01000000010", "Customer", AccountRole.Customer);
        var token = _tokenService.CreateToken(customer);

        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Admin_cannot_access_customer_billers_endpoint()
    {
        var admin = new Account("01000000011", "Admin", AccountRole.Admin);
        var token = _tokenService.CreateToken(admin);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/billers");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Admin_create_promotion_rejects_endDate_before_startDate()
    {
        var admin = new Account("01000000012", "Admin", AccountRole.Admin);
        var token = _tokenService.CreateToken(admin);

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/admin/promotions")
        {
            Content = JsonContent.Create(new
            {
                billerId = Guid.NewGuid(),
                startDate = "2026-12-20",
                endDate = "2026-12-10"
            })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
