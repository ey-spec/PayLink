// Logical purpose: Unit tests for the three real biller adapters (ElectroCoGateway, AquaCoGateway, TopUpNetGateway).
// Business purpose: Proves JSON, SOAP-style XML, error-code mapping (US-26), async AcceptedPending (US-27),
//                   and status re-query mapping (US-29, D-19) without needing live external servers.

using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using PayLink.Api.Modules.BillerIntegration.Application;
using PayLink.Api.Modules.BillerIntegration.Application.Adapters;
using PayLink.Api.Modules.BillerIntegration.Domain;

public class BillerAdapterTests
{
    [Fact]
    public async Task ElectroCo_handles_json_inquiry_pay_and_status_query()
    {
        var handler = new StubHttpHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/inquiries")
            {
                return JsonResponse("""{"ok":true,"billAmount":350.00}""");
            }
            if (req.RequestUri.AbsolutePath == "/api/payments")
            {
                return JsonResponse("""{"status":"confirmed","billerReference":"ELC-123"}""");
            }
            return JsonResponse("""{"status":"not_found"}""");
        });

        var http = new HttpClient(handler) { BaseAddress = new Uri("http://electroco.local") };
        var gateway = new ElectroCoGateway(http);

        var inquiry = await gateway.InquireAsync(new BillerInquiryRequest(Guid.NewGuid(), new Dictionary<string, string> { ["meter"] = "1234" }), CancellationToken.None);
        Assert.True(inquiry.Success);
        Assert.Equal(350.00m, inquiry.BillAmount);

        var pay = await gateway.PayAsync(new BillerPayRequest(Guid.NewGuid(), Guid.NewGuid(), 350.00m, new Dictionary<string, string>()), CancellationToken.None);
        Assert.Equal(BillerCallStatus.Confirmed, pay.Status);
        Assert.Equal("ELC-123", pay.BillerReference);

        var status = await gateway.QueryStatusAsync(new BillerStatusQueryRequest(Guid.NewGuid(), Guid.NewGuid(), 350.00m), CancellationToken.None);
        Assert.Equal(BillerCallStatus.TimedOut, status.Status);
    }

    [Fact]
    public async Task AquaCo_maps_xml_inquiry_paid_known_error_code_and_unknown_error_code()
    {
        var responses = new Queue<string>(
        [
            "<AquaCoInquiryResponse><Status>OK</Status><BillAmount>210.50</BillAmount></AquaCoInquiryResponse>",
            "<AquaCoPayResponse><Result>PAID</Result><ReceiptNo>AQUA-1</ReceiptNo></AquaCoPayResponse>",
            "<AquaCoPayResponse><Result>REFUSED</Result><ErrorCode>AQUA_INVALID_METER</ErrorCode></AquaCoPayResponse>",
            "<AquaCoPayResponse><Result>REFUSED</Result><ErrorCode>AQUA_WEIRD_CODE</ErrorCode></AquaCoPayResponse>"
        ]);

        var handler = new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(responses.Dequeue(), Encoding.UTF8, "application/xml")
        });

        var http = new HttpClient(handler) { BaseAddress = new Uri("http://aquaco.local") };
        var gateway = new AquaCoGateway(http, NullLogger<AquaCoGateway>.Instance);

        var inquiry = await gateway.InquireAsync(new BillerInquiryRequest(Guid.NewGuid(), new Dictionary<string, string>()), CancellationToken.None);
        Assert.True(inquiry.Success);
        Assert.Equal(210.50m, inquiry.BillAmount);

        var paid = await gateway.PayAsync(new BillerPayRequest(Guid.NewGuid(), Guid.NewGuid(), 210.50m, new Dictionary<string, string>()), CancellationToken.None);
        Assert.Equal(BillerCallStatus.Confirmed, paid.Status);
        Assert.Equal("AQUA-1", paid.BillerReference);

        var knownRefusal = await gateway.PayAsync(new BillerPayRequest(Guid.NewGuid(), Guid.NewGuid(), 210.50m, new Dictionary<string, string>()), CancellationToken.None);
        Assert.Equal(BillerCallStatus.Refused, knownRefusal.Status);
        Assert.Equal("The water meter number is invalid.", knownRefusal.FailureReason);

        var unknownRefusal = await gateway.PayAsync(new BillerPayRequest(Guid.NewGuid(), Guid.NewGuid(), 210.50m, new Dictionary<string, string>()), CancellationToken.None);
        Assert.Equal(BillerCallStatus.Refused, unknownRefusal.Status);
        Assert.Equal("The water utility refused the payment.", unknownRefusal.FailureReason);
    }

    [Fact]
    public async Task TopUpNet_returns_accepted_pending_on_pay_and_maps_status_queries()
    {
        var handler = new StubHttpHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/topup")
            {
                return JsonResponse("""{"status":"accepted","transactionId":"TOP-1"}""");
            }
            return JsonResponse("""{"status":"success","transactionId":"TOP-1"}""");
        });

        var http = new HttpClient(handler) { BaseAddress = new Uri("http://topupnet.local") };
        var gateway = new TopUpNetGateway(http, new ConfigurationBuilder().Build());

        Assert.False(gateway.SupportsInquiry);

        var pay = await gateway.PayAsync(new BillerPayRequest(Guid.NewGuid(), Guid.NewGuid(), 50.00m, new Dictionary<string, string>()), CancellationToken.None);
        Assert.Equal(BillerCallStatus.AcceptedPending, pay.Status);
        Assert.Equal("TOP-1", pay.BillerReference);

        var status = await gateway.QueryStatusAsync(new BillerStatusQueryRequest(Guid.NewGuid(), Guid.NewGuid(), 50.00m), CancellationToken.None);
        Assert.Equal(BillerCallStatus.Confirmed, status.Status);
    }

    [Fact]
    public async Task ElectroCoV2_uses_piasters_v2_fields_and_hmac_signature()
    {
        string? capturedBody = null;
        string? capturedSignature = null;

        var handler = new StubHttpHandler(req =>
        {
            capturedSignature = req.Headers.TryGetValues("X-ElectroCo-Signature", out var vals) ? vals.FirstOrDefault() : null;
            if (req.Content is not null)
            {
                capturedBody = req.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            }

            if (req.RequestUri!.AbsolutePath == "/api/v2/bills/inquire")
            {
                return JsonResponse("""{"success":true,"billAmountPiasters":35050}""");
            }

            return JsonResponse("""{"outcome":"settled","v2ReceiptId":"ELC2-99"}""");
        });

        var http = new HttpClient(handler) { BaseAddress = new Uri("http://electroco-v2.local") };
        var gateway = new ElectroCoV2Gateway(http, new ConfigurationBuilder().Build());

        var inquiry = await gateway.InquireAsync(new BillerInquiryRequest(Guid.NewGuid(), new Dictionary<string, string> { ["meter"] = "1234" }), CancellationToken.None);
        Assert.True(inquiry.Success);
        Assert.Equal(350.50m, inquiry.BillAmount);
        Assert.False(string.IsNullOrWhiteSpace(capturedSignature));

        var pay = await gateway.PayAsync(new BillerPayRequest(Guid.NewGuid(), Guid.NewGuid(), 350.50m, new Dictionary<string, string>()), CancellationToken.None);
        Assert.Equal(BillerCallStatus.Confirmed, pay.Status);
        Assert.Equal("ELC2-99", pay.BillerReference);
        Assert.Contains("\"amountPiasters\":35050", capturedBody);
        Assert.Contains("\"transactionUuid\":", capturedBody);
        Assert.False(string.IsNullOrWhiteSpace(capturedSignature));
    }

    private static HttpResponseMessage JsonResponse(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json")
    };

    private sealed class StubHttpHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

        public StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) => _responder = responder;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(_responder(request));
    }
}
