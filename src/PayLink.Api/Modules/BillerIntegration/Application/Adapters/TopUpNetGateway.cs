// Logical purpose: ADAPTER for TopUpNet (mobile top-ups) over asynchronous REST/JSON.
// Business purpose: Sends top-up requests that return AcceptedPending and wait for TopUpNet's callback,
//                   while supporting status re-queries for Unknown payments (FR-14, FR-15, US-27).

using System.Net.Http.Json;
using System.Text.Json;
using PayLink.Api.Modules.BillerIntegration.Domain;

namespace PayLink.Api.Modules.BillerIntegration.Application.Adapters;

public sealed class TopUpNetGateway : IBillerGateway
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;
    private readonly string _callbackUrl;

    public TopUpNetGateway(HttpClient http, IConfiguration configuration)
    {
        _http = http;
        _callbackUrl = configuration["Billers:TopUpNet:CallbackUrl"]
            ?? "http://localhost:8080/api/v1/callbacks/topupnet";
    }

    public string BillerCode => "TOPUPNET";
    public bool SupportsInquiry => false;

    public Task<BillerInquiryResult> InquireAsync(BillerInquiryRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(BillerInquiryResult.Failure("TopUpNet does not support bill inquiry."));

    public async Task<BillerPayResult> PayAsync(BillerPayRequest request, CancellationToken cancellationToken)
    {
        var payload = new
        {
            reference = request.Reference,
            serviceId = request.ServiceId,
            amount = request.Amount,
            inputValues = request.InputValues,
            callbackUrl = _callbackUrl
        };
        var rawRequest = JsonSerializer.Serialize(payload, JsonOptions);

        using var response = await _http.PostAsJsonAsync("api/topup", payload, JsonOptions, cancellationToken);
        var rawResponse = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            return BillerPayResult.TimedOut(rawRequest, $"TopUpNet returned HTTP {(int)response.StatusCode}.");
        }

        var body = JsonSerializer.Deserialize<TopUpNetResponse>(rawResponse, JsonOptions);
        return MapResponse(body, rawRequest, rawResponse);
    }

    public async Task<BillerPayResult> QueryStatusAsync(BillerStatusQueryRequest request, CancellationToken cancellationToken)
    {
        var rawRequest = $"GET api/topup/{request.Reference}/status";
        using var response = await _http.GetAsync($"api/topup/{request.Reference}/status", cancellationToken);
        var rawResponse = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            return BillerPayResult.TimedOut(rawRequest, $"TopUpNet status query returned HTTP {(int)response.StatusCode}.");
        }

        var body = JsonSerializer.Deserialize<TopUpNetResponse>(rawResponse, JsonOptions);
        return MapResponse(body, rawRequest, rawResponse);
    }

    private static BillerPayResult MapResponse(TopUpNetResponse? body, string rawRequest, string rawResponse)
    {
        var status = body?.Status?.Trim().ToLowerInvariant();
        return status switch
        {
            "accepted" => new BillerPayResult(
                BillerCallStatus.AcceptedPending, body?.TransactionId, null, rawRequest, rawResponse),
            "success" or "confirmed" => new BillerPayResult(
                BillerCallStatus.Confirmed, body?.TransactionId, null, rawRequest, rawResponse),
            "failed" or "refused" => new BillerPayResult(
                BillerCallStatus.Refused, null, body?.Reason ?? "TopUpNet refused the top-up.", rawRequest, rawResponse),
            _ => BillerPayResult.TimedOut(rawRequest, body?.Reason ?? "TopUpNet status is pending or not found.")
        };
    }

    private sealed record TopUpNetResponse(string? Status, string? TransactionId, string? Reason);
}
