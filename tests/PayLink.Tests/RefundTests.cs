// Logical purpose: Domain and HTTP tests for Section 6 (Refunds of completed payments).
// Business purpose: Verifies RefundRequest domain transitions (Pending -> Approved/Rejected, no double decision)
//                   and role-based access control / input validation for all 4 refund endpoints (US-37, FR-27, D-18).

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using PayLink.Api.Infrastructure.Auth;
using PayLink.Api.Modules.Accounts.Domain;
using PayLink.Api.Modules.Payments.Domain;

public class RefundTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;
    private readonly JwtTokenService _tokens = new(new ConfigurationBuilder().Build());

    public RefundTests(WebApplicationFactory<Program> factory) => _client = factory.CreateClient();

    private HttpRequestMessage Request(HttpMethod method, string url, AccountRole? role, object? body = null)
    {
        var req = new HttpRequestMessage(method, url);
        if (body is not null)
        {
            req.Content = JsonContent.Create(body);
        }

        if (role is not null)
        {
            var token = _tokens.CreateToken(new Account("01000000040", "Tester", role.Value));
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return req;
    }

    [Fact]
    public void RefundRequest_approve_moves_pending_to_approved_and_blocks_second_decision()
    {
        var req = new RefundRequest(Guid.NewGuid(), Guid.NewGuid(), 150.00m, "Paid wrong meter");
        var supportId = Guid.NewGuid();

        req.Approve(supportId);

        Assert.Equal(RefundRequestStatus.Approved, req.Status);
        Assert.Equal(supportId, req.DecidedBy);
        Assert.NotNull(req.DecidedAt);
        Assert.Throws<InvalidOperationException>(() => req.Approve(supportId));
        Assert.Throws<InvalidOperationException>(() => req.Reject(supportId));
    }

    [Fact]
    public void RefundRequest_reject_moves_pending_to_rejected_and_blocks_second_decision()
    {
        var req = new RefundRequest(Guid.NewGuid(), Guid.NewGuid(), 150.00m, "Paid wrong meter");
        var supportId = Guid.NewGuid();

        req.Reject(supportId);

        Assert.Equal(RefundRequestStatus.Rejected, req.Status);
        Assert.Equal(supportId, req.DecidedBy);
        Assert.NotNull(req.DecidedAt);
        Assert.Throws<InvalidOperationException>(() => req.Approve(supportId));
    }

    [Fact]
    public async Task Create_refund_request_requires_customer_role()
    {
        var unauth = await _client.SendAsync(Request(HttpMethod.Post, $"/api/v1/payments/{Guid.NewGuid()}/refund-requests", null, new { reason = "Mistake" }));
        var agent = await _client.SendAsync(Request(HttpMethod.Post, $"/api/v1/payments/{Guid.NewGuid()}/refund-requests", AccountRole.Agent, new { reason = "Mistake" }));

        Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, agent.StatusCode);
    }

    [Fact]
    public async Task Create_refund_request_with_empty_reason_returns_bad_request()
    {
        var response = await _client.SendAsync(Request(HttpMethod.Post, $"/api/v1/payments/{Guid.NewGuid()}/refund-requests", AccountRole.Customer, new { reason = "   " }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Support_refund_endpoints_require_support_role()
    {
        var customerList = await _client.SendAsync(Request(HttpMethod.Get, "/api/v1/support/refund-requests", AccountRole.Customer));
        var adminApprove = await _client.SendAsync(Request(HttpMethod.Post, $"/api/v1/support/refund-requests/{Guid.NewGuid()}/approve", AccountRole.Admin));
        var adminReject = await _client.SendAsync(Request(HttpMethod.Post, $"/api/v1/support/refund-requests/{Guid.NewGuid()}/reject", AccountRole.Admin, new { reason = "Invalid" }));

        Assert.Equal(HttpStatusCode.Forbidden, customerList.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, adminApprove.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, adminReject.StatusCode);
    }

    [Fact]
    public async Task List_refund_requests_with_invalid_status_returns_bad_request()
    {
        var response = await _client.SendAsync(Request(HttpMethod.Get, "/api/v1/support/refund-requests?status=UnknownStatus", AccountRole.Support));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Reject_refund_request_with_empty_reason_returns_bad_request()
    {
        var response = await _client.SendAsync(Request(HttpMethod.Post, $"/api/v1/support/refund-requests/{Guid.NewGuid()}/reject", AccountRole.Support, new { reason = "" }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
