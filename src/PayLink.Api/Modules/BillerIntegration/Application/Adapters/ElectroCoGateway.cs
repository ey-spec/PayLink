// Logical purpose: ADAPTER for ElectroCo (electricity bills) over REST/JSON.
// Business purpose: Translates PayLink's IBillerGateway contract to ElectroCo's HTTP JSON endpoints
//                   so ElectroCo API changes stay isolated to this class (FR-15, US-25, NFR-4).

using System.Net.Http.Json;
using System.Text.Json;
using PayLink.Api.Modules.BillerIntegration.Domain;

namespace PayLink.Api.Modules.BillerIntegration.Application.Adapters;

public sealed class ElectroCoGateway : IBillerGateway
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;

    public ElectroCoGateway(HttpClient http) => _http = http;

    public string BillerCode => "ELECTROCO";
    public bool SupportsInquiry => true;

    public async Task<BillerInquiryResult> InquireAsync(BillerInquiryRequest request, CancellationToken cancellationToken)
    {
        var payload = new { serviceId = request.ServiceId, inputValues = request.InputValues };
        using var response = await _http.PostAsJsonAsync("api/inquiries", payload, JsonOptions, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            return BillerInquiryResult.Failure($"ElectroCo inquiry failed with HTTP {(int)response.StatusCode}.");
        }

        var body = await response.Content.ReadFromJsonAsync<ElectroCoInquiryResponse>(JsonOptions, cancellationToken);
        if (body is null || !body.Ok)
        {
            return BillerInquiryResult.Failure(body?.Error ?? "ElectroCo inquiry failed.");
        }

        return BillerInquiryResult.Ok(body.BillAmount);
    }

    public async Task<BillerPayResult> PayAsync(BillerPayRequest request, CancellationToken cancellationToken)
    {
        var payload = new
        {
            reference = request.Reference,
            serviceId = request.ServiceId,
            amount = request.Amount,
            inputValues = request.InputValues
        };
        var rawRequest = JsonSerializer.Serialize(payload, JsonOptions);

        using var response = await _http.PostAsJsonAsync("api/payments", payload, JsonOptions, cancellationToken);
        var rawResponse = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            return BillerPayResult.TimedOut(rawRequest, $"ElectroCo returned HTTP {(int)response.StatusCode}.");
        }

        var body = JsonSerializer.Deserialize<ElectroCoPayResponse>(rawResponse, JsonOptions);
        return MapPayResponse(body, rawRequest, rawResponse);
    }

    public async Task<BillerPayResult> QueryStatusAsync(BillerStatusQueryRequest request, CancellationToken cancellationToken)
    {
        var rawRequest = $"GET api/payments/{request.Reference}/status";
        using var response = await _http.GetAsync($"api/payments/{request.Reference}/status", cancellationToken);
        var rawResponse = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            return BillerPayResult.TimedOut(rawRequest, $"ElectroCo status query returned HTTP {(int)response.StatusCode}.");
        }

        var body = JsonSerializer.Deserialize<ElectroCoPayResponse>(rawResponse, JsonOptions);
        return MapPayResponse(body, rawRequest, rawResponse);
    }

    private static BillerPayResult MapPayResponse(ElectroCoPayResponse? body, string rawRequest, string rawResponse)
    {
        var status = body?.Status?.Trim().ToLowerInvariant();
        return status switch
        {
            "confirmed" or "paid" => new BillerPayResult(
                BillerCallStatus.Confirmed, body?.BillerReference, null, rawRequest, rawResponse),
            "refused" => new BillerPayResult(
                BillerCallStatus.Refused, null, body?.Reason ?? "ElectroCo refused the payment.", rawRequest, rawResponse),
            _ => BillerPayResult.TimedOut(rawRequest, body?.Reason ?? "ElectroCo did not confirm payment status.")
        };
    }

    private sealed record ElectroCoInquiryResponse(bool Ok, decimal BillAmount, string? Error);
    private sealed record ElectroCoPayResponse(string? Status, string? BillerReference, string? Reason);
}
