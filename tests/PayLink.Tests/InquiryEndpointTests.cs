// Logical purpose: HTTP tests for POST /api/v1/inquiries access control (no database needed).
// Business purpose: Only Customers and Agents may ask for a quote; everyone else gets 401 or 403.

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using PayLink.Api.Infrastructure.Auth;
using PayLink.Api.Modules.Accounts.Domain;

public class InquiryEndpointTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;
    private readonly JwtTokenService _tokens = new(new ConfigurationBuilder().Build());

    public InquiryEndpointTests(WebApplicationFactory<Program> factory) => _client = factory.CreateClient();

    [Fact]
    public async Task Inquiry_requires_authentication()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/inquiries", new { serviceId = Guid.NewGuid() });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Admin_cannot_create_an_inquiry()
    {
        var token = _tokens.CreateToken(new Account("01000000020", "Admin", AccountRole.Admin));
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/inquiries")
        {
            Content = JsonContent.Create(new { serviceId = Guid.NewGuid() })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}