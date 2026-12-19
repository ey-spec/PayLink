// Logical purpose: ADAPTER for AquaCo (water bills) using SOAP-style XML over HTTP.
// Business purpose: Translates PayLink's contract to AquaCo's XML envelopes and maps AquaCo error codes
//                   to clear customer messages, falling back to a generic message while logging unknown codes (US-26).

using System.Globalization;
using System.Text;
using System.Xml.Linq;
using PayLink.Api.Modules.BillerIntegration.Domain;

namespace PayLink.Api.Modules.BillerIntegration.Application.Adapters;

public sealed class AquaCoGateway : IBillerGateway
{
    private static readonly Dictionary<string, string> ErrorMessages = new(StringComparer.OrdinalIgnoreCase)
    {
        ["AQUA_INVALID_METER"] = "The water meter number is invalid.",
        ["AQUA_OVERPAYMENT"] = "Payment amount exceeds the billed water amount.",
        ["AQUA_ALREADY_PAID"] = "This water bill has already been paid.",
        ["AQUA_ACCOUNT_CLOSED"] = "This water meter account is closed."
    };

    private readonly HttpClient _http;
    private readonly ILogger<AquaCoGateway> _logger;

    public AquaCoGateway(HttpClient http, ILogger<AquaCoGateway> logger)
    {
        _http = http;
        _logger = logger;
    }

    public string BillerCode => "AQUACO";
    public bool SupportsInquiry => true;

    public async Task<BillerInquiryResult> InquireAsync(BillerInquiryRequest request, CancellationToken cancellationToken)
    {
        var xml = new XDocument(
            new XElement("AquaCoInquiryRequest",
                new XElement("ServiceId", request.ServiceId),
                new XElement("Fields", request.InputValues.Select(kv =>
                    new XElement("Field", new XAttribute("name", kv.Key), kv.Value))))).ToString(SaveOptions.DisableFormatting);

        using var content = new StringContent(xml, Encoding.UTF8, "application/xml");
        using var response = await _http.PostAsync("soap/inquire", content, cancellationToken);
        var rawResponse = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            return BillerInquiryResult.Failure($"AquaCo inquiry failed with HTTP {(int)response.StatusCode}.");
        }

        var root = XDocument.Parse(rawResponse).Root;
        var status = root?.Element("Status")?.Value?.Trim();
        if (!string.Equals(status, "OK", StringComparison.OrdinalIgnoreCase))
        {
            var code = root?.Element("ErrorCode")?.Value?.Trim();
            return BillerInquiryResult.Failure(MapErrorCode(code));
        }

        var amountText = root?.Element("BillAmount")?.Value?.Trim();
        return decimal.TryParse(amountText, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount)
            ? BillerInquiryResult.Ok(amount)
            : BillerInquiryResult.Failure("AquaCo returned an invalid bill amount.");
    }

    public async Task<BillerPayResult> PayAsync(BillerPayRequest request, CancellationToken cancellationToken)
    {
        var rawRequest = new XDocument(
            new XElement("AquaCoPayRequest",
                new XElement("TransactionRef", request.Reference),
                new XElement("ServiceId", request.ServiceId),
                new XElement("AmountEgp", request.Amount.ToString("0.00", CultureInfo.InvariantCulture)),
                new XElement("Fields", request.InputValues.Select(kv =>
                    new XElement("Field", new XAttribute("name", kv.Key), kv.Value))))).ToString(SaveOptions.DisableFormatting);

        using var content = new StringContent(rawRequest, Encoding.UTF8, "application/xml");
        using var response = await _http.PostAsync("soap/pay", content, cancellationToken);
        var rawResponse = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            return BillerPayResult.TimedOut(rawRequest, $"AquaCo returned HTTP {(int)response.StatusCode}.");
        }

        return ParseOutcome(rawRequest, rawResponse);
    }

    public async Task<BillerPayResult> QueryStatusAsync(BillerStatusQueryRequest request, CancellationToken cancellationToken)
    {
        var rawRequest = new XDocument(
            new XElement("AquaCoStatusRequest",
                new XElement("TransactionRef", request.Reference))).ToString(SaveOptions.DisableFormatting);

        using var content = new StringContent(rawRequest, Encoding.UTF8, "application/xml");
        using var response = await _http.PostAsync("soap/status", content, cancellationToken);
        var rawResponse = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            return BillerPayResult.TimedOut(rawRequest, $"AquaCo status query returned HTTP {(int)response.StatusCode}.");
        }

        return ParseOutcome(rawRequest, rawResponse);
    }

    private BillerPayResult ParseOutcome(string rawRequest, string rawResponse)
    {
        var root = XDocument.Parse(rawResponse).Root;
        var result = root?.Element("Result")?.Value?.Trim().ToUpperInvariant();
        var receipt = root?.Element("ReceiptNo")?.Value?.Trim();
        var errorCode = root?.Element("ErrorCode")?.Value?.Trim();

        return result switch
        {
            "PAID" => new BillerPayResult(BillerCallStatus.Confirmed, receipt, null, rawRequest, rawResponse),
            "REFUSED" => new BillerPayResult(BillerCallStatus.Refused, null, MapErrorCode(errorCode), rawRequest, rawResponse),
            _ => BillerPayResult.TimedOut(rawRequest, "AquaCo payment status is not yet confirmed.")
        };
    }

    private string MapErrorCode(string? errorCode)
    {
        if (!string.IsNullOrWhiteSpace(errorCode) && ErrorMessages.TryGetValue(errorCode, out var mapped))
        {
            return mapped;
        }

        // US-26: unknown AquaCo error codes become a generic message and the raw code is logged.
        _logger.LogWarning("Unknown AquaCo error code '{ErrorCode}'.", errorCode);
        return "The water utility refused the payment.";
    }
}
