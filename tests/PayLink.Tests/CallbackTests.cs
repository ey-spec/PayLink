// Logical purpose: Domain and HTTP tests for Section 8 (TopUpNet biller callback).
// Business purpose: Verifies that POST /api/v1/callbacks/topupnet is public (D-23), rejects invalid
//                   status payloads with 400 Bad Request, and constructs BillerCallback audit rows.

using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using PayLink.Api.Modules.BillerIntegration.Domain;

public class CallbackTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;

    public CallbackTests(WebApplicationFactory<Program> factory) => _client = factory.CreateClient();

    [Fact]
    public void BillerCallback_stores_reference_payload_and_outcome()
    {
        var cb = new BillerCallback(null, "ref-123", "{\"status\":\"success\"}", CallbackOutcome.UnknownReference);

        Assert.Null(cb.PaymentId);
        Assert.Equal("ref-123", cb.Reference);
        Assert.Equal(CallbackOutcome.UnknownReference, cb.Outcome);
    }

    [Fact]
    public async Task TopUpNet_callback_allows_anonymous_and_rejects_invalid_status()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/callbacks/topupnet", new
        {
            reference = Guid.NewGuid().ToString(),
            status = "pending"
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task TopUpNet_callback_rejects_empty_status()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/callbacks/topupnet", new
        {
            reference = Guid.NewGuid().ToString(),
            status = ""
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
