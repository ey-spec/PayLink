// Logical purpose: Domain and HTTP tests for Section 7 (Account blocks).
// Business purpose: Verifies AccountBlock factory methods, active-at-time checks, Lift() domain guard,
//                   and Support-only role authorization / input validation for all 3 block endpoints (US-24, FR-21, D-10).

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using PayLink.Api.Infrastructure.Auth;
using PayLink.Api.Modules.Accounts.Domain;
using PayLink.Api.Modules.Fraud.Domain;

public class AccountBlockTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;
    private readonly JwtTokenService _tokens = new(new ConfigurationBuilder().Build());

    public AccountBlockTests(WebApplicationFactory<Program> factory) => _client = factory.CreateClient();

    private HttpRequestMessage Request(HttpMethod method, string url, AccountRole? role, object? body = null)
    {
        var req = new HttpRequestMessage(method, url);
        if (body is not null)
        {
            req.Content = JsonContent.Create(body);
        }

        if (role is not null)
        {
            var token = _tokens.CreateToken(new Account("01000000050", "Tester", role.Value));
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return req;
    }

    [Fact]
    public void Support_block_has_no_expiry_and_lift_prevents_double_lift()
    {
        var block = AccountBlock.CreateSupportBlock(Guid.NewGuid(), Guid.NewGuid(), "Suspected fraud");
        var now = DateTime.UtcNow;

        Assert.Equal(BlockType.ManualSupport, block.Type);
        Assert.Null(block.Until);
        Assert.True(block.IsActiveAt(now.AddYears(10)));

        var supportId = Guid.NewGuid();
        block.Lift(supportId, now);

        Assert.Equal(supportId, block.LiftedBy);
        Assert.Equal(now, block.LiftedAt);
        Assert.False(block.IsActiveAt(now));
        Assert.Throws<InvalidOperationException>(() => block.Lift(supportId, now));
    }

    [Fact]
    public void Velocity_block_expires_after_duration()
    {
        var block = AccountBlock.CreateVelocityBlock(Guid.NewGuid(), Guid.NewGuid(), "Velocity", TimeSpan.FromMinutes(10));

        Assert.Equal(BlockType.TemporaryVelocity, block.Type);
        Assert.NotNull(block.Until);
        Assert.True(block.IsActiveAt(block.BlockedAt.AddMinutes(5)));
        Assert.False(block.IsActiveAt(block.BlockedAt.AddMinutes(11)));
    }

    [Fact]
    public async Task Support_account_block_endpoints_require_support_role()
    {
        var unauth = await _client.SendAsync(Request(HttpMethod.Get, "/api/v1/support/accounts?phone=01000000001", null));
        var customerGet = await _client.SendAsync(Request(HttpMethod.Get, "/api/v1/support/accounts?phone=01000000001", AccountRole.Customer));
        var adminPost = await _client.SendAsync(Request(HttpMethod.Post, $"/api/v1/support/accounts/{Guid.NewGuid()}/blocks", AccountRole.Admin, new { reason = "Fraud" }));
        var customerDelete = await _client.SendAsync(Request(HttpMethod.Delete, $"/api/v1/support/accounts/{Guid.NewGuid()}/blocks", AccountRole.Customer, new { reason = "Cleared" }));

        Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, customerGet.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, adminPost.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, customerDelete.StatusCode);
    }

    [Fact]
    public async Task Find_account_without_phone_returns_bad_request()
    {
        var response = await _client.SendAsync(Request(HttpMethod.Get, "/api/v1/support/accounts?phone=   ", AccountRole.Support));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Add_and_lift_blocks_with_empty_reason_return_bad_request()
    {
        var addRes = await _client.SendAsync(Request(HttpMethod.Post, $"/api/v1/support/accounts/{Guid.NewGuid()}/blocks", AccountRole.Support, new { reason = "" }));
        var liftRes = await _client.SendAsync(Request(HttpMethod.Delete, $"/api/v1/support/accounts/{Guid.NewGuid()}/blocks", AccountRole.Support, new { reason = "  " }));

        Assert.Equal(HttpStatusCode.BadRequest, addRes.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, liftRes.StatusCode);
    }
}
