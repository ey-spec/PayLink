// Logical purpose: The Adapter interface every biller integration implements, plus its request and result types.
// Business purpose: The rest of PayLink only sees this PayLink-shaped contract, never REST/XML/signing details.
//                   That is what lets ElectroCo v2 change only one class (§2.4, NFR-4, §2.7 case 8).
using PayLink.Api.Modules.BillerIntegration.Domain;
namespace PayLink.Api.Modules.BillerIntegration.Application;

public interface IBillerGateway
{
    // Matches billers.code, so the Factory can find this adapter.
    string BillerCode { get; }

    // False for billers with no live inquiry (TopUpNet, NetCo). Pending D-21.
    bool SupportsInquiry { get; }

    // Asks the biller what the customer owes. Adapters throw on timeout or network failure.
    Task<BillerInquiryResult> InquireAsync(BillerInquiryRequest request, CancellationToken cancellationToken);

    // Sends the payment. The reference is stable across retries so the biller can recognise a repeat (D-3).
    // The CALLER enforces the timeout through the token; adapters must honour cancellation.
    Task<BillerPayResult> PayAsync(BillerPayRequest request, CancellationToken cancellationToken);

    // Re-queries an existing payment using the same stable Reference (FR-13, US-29, D-3).
    Task<BillerPayResult> QueryStatusAsync(BillerStatusQueryRequest request, CancellationToken cancellationToken);
}

public sealed record BillerInquiryRequest(Guid ServiceId, IReadOnlyDictionary<string, string> InputValues);

public sealed record BillerInquiryResult(bool Success, decimal BillAmount, string? ErrorReason)
{
    public static BillerInquiryResult Ok(decimal billAmount) => new(true, billAmount, null);
    public static BillerInquiryResult Failure(string reason) => new(false, 0.00m, reason);
}

public sealed record BillerPayRequest(
    Guid Reference, Guid ServiceId, decimal Amount, IReadOnlyDictionary<string, string> InputValues);

public sealed record BillerStatusQueryRequest(Guid Reference, Guid ServiceId, decimal Amount);

// Status uses PayLink's own vocabulary: the adapter hides every biller-specific code (NFR-4).
public sealed record BillerPayResult(
    BillerCallStatus Status, string? BillerReference, string? FailureReason, string RawRequest, string? RawResponse)
{
    public static BillerPayResult TimedOut(string rawRequest, string note) =>
        new(BillerCallStatus.TimedOut, null, note, rawRequest, null);
}

