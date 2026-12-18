// Logical purpose: HTTP tests for POST and GET /api/v1/payments access control and header validation (no database).
// Business purpose: Only Customers and Agents may pay, and a payment request without an Idempotency-Key is refused
//                   before anything is created (FR-10, US-17).

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using PayLink.Api.Infrastructure.Auth;
using PayLink.Api.Modules.Accounts.Domain;

public class PaymentEndpointTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;
    private readonly JwtTokenService _tokens = new(new ConfigurationBuilder().Build());

    public PaymentEndpointTests(WebApplicationFactory<Program> factory) => _client = factory.CreateClient();

    private HttpRequestMessage Post(AccountRole? role, object body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payments") { Content = JsonContent.Create(body) };
        if (role is not null)
        {
            var token = _tokens.CreateToken(new Account("01000000030", "Tester", role.Value));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
        return request;
    }

    [Fact]
    public async Task Pay_requires_authentication()
    {
        var response = await _client.SendAsync(Post(null, new { inquiryId = Guid.NewGuid() }));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Admin_cannot_pay()
    {
        var response = await _client.SendAsync(Post(AccountRole.Admin, new { inquiryId = Guid.NewGuid() }));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Pay_without_idempotency_key_is_a_bad_request()
    {
        var response = await _client.SendAsync(Post(AccountRole.Customer, new { inquiryId = Guid.NewGuid() }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Get_payment_requires_authentication()
    {
        var response = await _client.GetAsync($"/api/v1/payments/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}