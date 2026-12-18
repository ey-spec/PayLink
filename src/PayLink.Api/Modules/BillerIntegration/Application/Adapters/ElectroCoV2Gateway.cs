// Logical purpose: ADAPTER for ElectroCo API v2 (electricity bills) over signed REST/JSON.
// Business purpose: Absorbs the Phase 2 ElectroCo v2 change request (§2.4, NFR-4): changed JSON field names,
//                   amounts converted between EGP and piasters (x100), and HMAC-SHA256 request signing—
//                   without modifying PaymentService or any module outside BillerIntegration.

using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PayLink.Api.Modules.BillerIntegration.Domain;

namespace PayLink.Api.Modules.BillerIntegration.Application.Adapters;

public sealed class ElectroCoV2Gateway : IBillerGateway
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;
    private readonly byte[] _signingSecret;

    public ElectroCoV2Gateway(HttpClient http, IConfiguration configuration)
    {
        _http = http;
        var secret = configuration["Billers:ElectroCoV2:SigningSecret"] ?? "electroco-v2-dev-secret";
        _signingSecret = Encoding.UTF8.GetBytes(secret);
    }

    public string BillerCode => "ELECTROCO_V2";
    public bool SupportsInquiry => true;

    public async Task<BillerInquiryResult> InquireAsync(BillerInquiryRequest request, CancellationToken cancellationToken)
    {
        var payload = new
        {
            serviceUuid = request.ServiceId,
            subscriberInputs = request.InputValues
        };

        using var httpReq = CreateSignedPost("api/v2/bills/inquire", payload, out _);
        using var response = await _http.SendAsync(httpReq, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            return BillerInquiryResult.Failure($"ElectroCo v2 inquiry failed with HTTP {(int)response.StatusCode}.");
        }

        var body = await response.Content.ReadFromJsonAsync<ElectroCoV2InquiryResponse>(JsonOptions, cancellationToken);
        if (body is null || !body.Success)
        {
            return BillerInquiryResult.Failure(body?.ErrorDetail ?? "ElectroCo v2 inquiry failed.");
        }

        return BillerInquiryResult.Ok(decimal.Round(body.BillAmountPiasters / 100m, 2));
    }

    public async Task<BillerPayResult> PayAsync(BillerPayRequest request, CancellationToken cancellationToken)
    {
        var payload = new
        {
            transactionUuid = request.Reference,
            serviceUuid = request.ServiceId,
            amountPiasters = (long)decimal.Round(request.Amount * 100m, 0),
            subscriberInputs = request.InputValues
        };

        using var httpReq = CreateSignedPost("api/v2/bills/pay", payload, out var rawRequest);
        using var response = await _http.SendAsync(httpReq, cancellationToken);
        var rawResponse = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            return BillerPayResult.TimedOut(rawRequest, $"ElectroCo v2 returned HTTP {(int)response.StatusCode}.");
        }

        var body = JsonSerializer.Deserialize<ElectroCoV2PayResponse>(rawResponse, JsonOptions);
        return MapResponse(body, rawRequest, rawResponse);
    }

    public async Task<BillerPayResult> QueryStatusAsync(BillerStatusQueryRequest request, CancellationToken cancellationToken)
    {
        var path = $"api/v2/bills/{request.Reference}/status";
        using var httpReq = new HttpRequestMessage(HttpMethod.Get, path);
        httpReq.Headers.Add("X-ElectroCo-Signature", ComputeSignature(path));

        using var response = await _http.SendAsync(httpReq, cancellationToken);
        var rawResponse = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            return BillerPayResult.TimedOut($"GET {path}", $"ElectroCo v2 status query returned HTTP {(int)response.StatusCode}.");
        }

        var body = JsonSerializer.Deserialize<ElectroCoV2PayResponse>(rawResponse, JsonOptions);
        return MapResponse(body, $"GET {path}", rawResponse);
    }

    private HttpRequestMessage CreateSignedPost(string path, object payload, out string rawJson)
    {
        rawJson = JsonSerializer.Serialize(payload, JsonOptions);
        var message = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(rawJson, Encoding.UTF8, "application/json")
        };
        message.Headers.Add("X-ElectroCo-Signature", ComputeSignature(rawJson));
        return message;
    }

    private string ComputeSignature(string content) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(_signingSecret, Encoding.UTF8.GetBytes(content)));

    private static BillerPayResult MapResponse(ElectroCoV2PayResponse? body, string rawRequest, string rawResponse)
    {
        var outcome = body?.Outcome?.Trim().ToLowerInvariant();
        return outcome switch
        {
            "settled" or "confirmed" => new BillerPayResult(
                BillerCallStatus.Confirmed, body?.V2ReceiptId, null, rawRequest, rawResponse),
            "declined" or "refused" => new BillerPayResult(
                BillerCallStatus.Refused, null, body?.ErrorDetail ?? "ElectroCo v2 declined the payment.", rawRequest, rawResponse),
            _ => BillerPayResult.TimedOut(rawRequest, body?.ErrorDetail ?? "ElectroCo v2 status is not confirmed.")
        };
    }

    private sealed record ElectroCoV2InquiryResponse(bool Success, long BillAmountPiasters, string? ErrorDetail);
    private sealed record ElectroCoV2PayResponse(string? Outcome, string? V2ReceiptId, string? ErrorDetail);
}
