// Logical purpose: Automated unit and HTTP pipeline tests for JWT auth, role authorization, and Account domain rules.
// Business purpose: Verifies stateless token issuance/validation, 401/403 access control on Accounts & Wallet endpoints,
//                   and US-02 verification level upgrade behavior without requiring a live database in CI.

using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using PayLink.Api.Infrastructure.Auth;
using PayLink.Api.Modules.Accounts.Domain;

public class AuthAndWalletTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;
    private readonly JwtTokenService _tokenService;

    public AuthAndWalletTests(WebApplicationFactory<Program> factory)
    {
        _client = factory.CreateClient();
        var config = new ConfigurationBuilder().Build();
        _tokenService = new JwtTokenService(config);
    }

    [Fact]
    public void JwtTokenService_creates_and_validates_token()
    {
        var account = new Account("01000000001", "Test User", AccountRole.Customer);
        var token = _tokenService.CreateToken(account);

        var valid = _tokenService.TryValidateToken(token, out var id, out var role);

        Assert.True(valid);
        Assert.Equal(account.Id, id);
        Assert.Equal(nameof(AccountRole.Customer), role);
    }

    [Fact]
    public void Account_UpgradeToVerified_is_idempotent()
    {
        var account = new Account("01000000002", "Basic User", AccountRole.Customer);

        Assert.True(account.UpgradeToVerified());
        Assert.Equal(VerificationLevel.Verified, account.Level);
        Assert.False(account.UpgradeToVerified());
    }

    [Theory]
    [InlineData("/api/v1/me")]
    [InlineData("/api/v1/wallets/me")]
    [InlineData("/api/v1/wallets/me/transactions")]
    public async Task Protected_endpoints_return_401_without_token(string path)
    {
        var response = await _client.GetAsync(path);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Customer_cannot_call_admin_upgrade_endpoint()
    {
        var customer = new Account("01000000003", "Customer", AccountRole.Customer);
        var token = _tokenService.CreateToken(customer);

        using var request = new HttpRequestMessage(
            HttpMethod.Patch,
            $"/api/v1/admin/accounts/{Guid.NewGuid()}/level");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Customer_cannot_call_agent_topup_endpoint()
    {
        var customer = new Account("01000000004", "Customer", AccountRole.Customer);
        var token = _tokenService.CreateToken(customer);

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/agent/topups");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
