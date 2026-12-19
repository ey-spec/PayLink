// Logical purpose: Automated test for §2.7 Hard Case 8 (Adding a new biller without modifying existing modules).
// Business purpose: Proves NFR-4 & US-30: adding a new IBillerGateway implementation and registering it in
//                   BillerGatewayFactory integrates the new biller with zero changes to PaymentService or factory code.

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using PayLink.Api.Modules.BillerIntegration.Application;
using PayLink.Api.Modules.BillerIntegration.Application.Adapters;
using PayLink.Api.Modules.BillerIntegration.Domain;

namespace PayLink.Tests.HardCases;

public class HardCase08_NewBillerExtensibilityTests
{
    [Fact]
    public async Task Adding_a_new_biller_requires_only_an_adapter_and_factory_registration()
    {
        var gateways = new IBillerGateway[]
        {
            new ElectroCoGateway(new HttpClient { BaseAddress = new Uri("http://electroco.local") }),
            new AquaCoGateway(new HttpClient { BaseAddress = new Uri("http://aquaco.local") }, NullLogger<AquaCoGateway>.Instance),
            new TopUpNetGateway(new HttpClient { BaseAddress = new Uri("http://topupnet.local") }, new ConfigurationBuilder().Build()),
            new GasCoGateway()
        };

        var factory = new BillerGatewayFactory(gateways);

        var resolved = factory.GetFor("GASCO");
        Assert.NotNull(resolved);
        Assert.True(resolved!.SupportsInquiry);

        var inquiry = await resolved.InquireAsync(new BillerInquiryRequest(Guid.NewGuid(), new Dictionary<string, string>()), CancellationToken.None);
        Assert.True(inquiry.Success);
        Assert.Equal(125.00m, inquiry.BillAmount);

        var pay = await resolved.PayAsync(new BillerPayRequest(Guid.NewGuid(), Guid.NewGuid(), 125.00m, new Dictionary<string, string>()), CancellationToken.None);
        Assert.Equal(BillerCallStatus.Confirmed, pay.Status);
    }

    private sealed class GasCoGateway : IBillerGateway
    {
        public string BillerCode => "GASCO";
        public bool SupportsInquiry => true;

        public Task<BillerInquiryResult> InquireAsync(BillerInquiryRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(BillerInquiryResult.Ok(125.00m));

        public Task<BillerPayResult> PayAsync(BillerPayRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(new BillerPayResult(BillerCallStatus.Confirmed, $"GAS-{request.Reference:N}", null, "gas-req", "gas-ok"));

        public Task<BillerPayResult> QueryStatusAsync(BillerStatusQueryRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(new BillerPayResult(BillerCallStatus.Confirmed, $"GAS-{request.Reference:N}", null, "gas-q", "gas-ok"));
    }
}
