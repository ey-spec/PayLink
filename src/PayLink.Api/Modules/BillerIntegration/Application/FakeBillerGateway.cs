// Logical purpose: TEMPORARY development stand-in for a real biller adapter. Delete it when the real adapters exist.
// Business purpose: Lets us run and demo POST /inquiries before the mock billers are built.
//                   It always answers 350.00 EGP, and fails if any input value is "0000" so you can test the 502 path.
using PayLink.Api.Modules.BillerIntegration.Domain;
namespace PayLink.Api.Modules.BillerIntegration.Application;

public sealed class FakeBillerGateway : IBillerGateway
{
    public FakeBillerGateway(string billerCode) => BillerCode = billerCode;

    public string BillerCode { get; }
    public bool SupportsInquiry => true;

    public Task<BillerInquiryResult> InquireAsync(BillerInquiryRequest request, CancellationToken cancellationToken)
    {
        if (request.InputValues.Values.Any(v => v == "0000"))
        {
            return Task.FromResult(BillerInquiryResult.Failure("Biller unavailable (fake)."));
        }

        return Task.FromResult(BillerInquiryResult.Ok(350.00m));
    }
}