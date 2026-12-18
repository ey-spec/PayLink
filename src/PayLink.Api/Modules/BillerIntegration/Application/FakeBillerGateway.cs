// Logical purpose: TEMPORARY development stand-in for a real biller adapter. Delete it when the real adapters exist.
// Business purpose: Lets us run and demo POST /inquiries before the mock billers are built.
//                   It always answers 350.00 EGP, and fails if any input value is "0000" so you can test the 502 path.
using PayLink.Api.Modules.BillerIntegration.Domain;
namespace PayLink.Api.Modules.BillerIntegration.Application;

public sealed class FakeBillerGateway : IBillerGateway
{
    public FakeBillerGateway(string billerCode, bool supportsInquiry = true)
    {
        BillerCode = billerCode;
        SupportsInquiry = supportsInquiry;
    }

    public string BillerCode { get; }
    public bool SupportsInquiry { get; }

    public Task<BillerInquiryResult> InquireAsync(BillerInquiryRequest request, CancellationToken cancellationToken)
    {
        if (request.InputValues.Values.Any(v => v == "0000"))
        {
            return Task.FromResult(BillerInquiryResult.Failure("Biller unavailable (fake)."));
        }

        return Task.FromResult(BillerInquiryResult.Ok(350.00m));
    }

    // 1111 = refused, 2222 = takes 12 s (timeout), 3333 = accepted and waits for a callback, anything else = paid.
    public async Task<BillerPayResult> PayAsync(BillerPayRequest request, CancellationToken cancellationToken)
    {
        var raw = $"fake pay reference={request.Reference} amount={request.Amount}";

        if (request.InputValues.Values.Contains("2222"))
        {
            await Task.Delay(TimeSpan.FromSeconds(12), cancellationToken);
        }

        if (request.InputValues.Values.Contains("1111"))
        {
            return new BillerPayResult(BillerCallStatus.Refused, null, "The biller refused the payment (fake).", raw, "refused");
        }

        if (request.InputValues.Values.Contains("3333"))
        {
            return new BillerPayResult(BillerCallStatus.AcceptedPending, $"FAKE-{request.Reference:N}", null, raw, "accepted");
        }

        return new BillerPayResult(BillerCallStatus.Confirmed, $"FAKE-{request.Reference:N}", null, raw, "paid");
    }
}