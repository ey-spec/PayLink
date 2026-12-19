// Logical purpose: Standalone mock server for ElectroCo (REST/JSON), AquaCo (SOAP-style XML), and TopUpNet (async JSON + callback).
// Business purpose: Satisfies brief §2.4 & §3.4: runs as separate mock biller containers in docker-compose so PayLink.Api
//                   exercises real HTTP/JSON/XML protocols, delays, refusals, and callbacks.

using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddHttpClient();
var app = builder.Build();

var mode = (app.Configuration["BILLER_MODE"] ?? "ALL").Trim().ToUpperInvariant();
var electroDelayMs = app.Configuration.GetValue<int?>("ELECTROCO_TIMEOUT_MS") ?? 12_000;
var aquaDelayMs = app.Configuration.GetValue<int?>("AQUACO_DELAY_MS") ?? 2_000;
var topUpDelayMs = app.Configuration.GetValue<int?>("TOPUPNET_DELAY_MS") ?? 2_000;

var electroPayments = new ConcurrentDictionary<Guid, (string Status, string? BillerRef, string? Reason)>();
var aquaPayments = new ConcurrentDictionary<Guid, (string Result, string? ReceiptNo, string? ErrorCode)>();
var topUpPayments = new ConcurrentDictionary<Guid, (string Status, string TxId, string? Reason)>();

app.MapGet("/health", () => Results.Ok(new { status = "healthy", mode }));

if (mode is "ALL" or "ELECTROCO")
{
    app.MapPost("/api/inquiries", async (HttpRequest req) =>
    {
        var body = await JsonSerializer.DeserializeAsync<ElectroInquiryDto>(req.Body, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        if (body?.InputValues?.Values.Any(v => v == "0000") == true)
        {
            return Results.Ok(new { ok = false, billAmount = 0.00m, error = "Meter number not found at ElectroCo." });
        }

        return Results.Ok(new { ok = true, billAmount = 350.00m, error = (string?)null });
    });

    app.MapPost("/api/payments", async (HttpRequest req, CancellationToken ct) =>
    {
        var body = await JsonSerializer.DeserializeAsync<ElectroPayDto>(req.Body, new JsonSerializerOptions(JsonSerializerDefaults.Web), ct);
        if (body is null)
        {
            return Results.BadRequest();
        }

        var values = body.InputValues?.Values.ToArray() ?? [];
        if (values.Contains("2222"))
        {
            // Delay past PayLink's 10s timeout (§2.7 case 2), while recording Confirmed for later re-query.
            electroPayments[body.Reference] = ("confirmed", $"ELC-{body.Reference:N}", null);
            await Task.Delay(electroDelayMs, ct);
        }

        if (values.Contains("1111"))
        {
            electroPayments[body.Reference] = ("refused", null, "Invalid electricity meter.");
            return Results.Ok(new { status = "refused", billerReference = (string?)null, reason = "Invalid electricity meter." });
        }

        var billerRef = $"ELC-{body.Reference:N}";
        electroPayments[body.Reference] = ("confirmed", billerRef, null);
        return Results.Ok(new { status = "confirmed", billerReference = billerRef, reason = (string?)null });
    });

    app.MapGet("/api/payments/{reference:guid}/status", (Guid reference) =>
    {
        if (electroPayments.TryGetValue(reference, out var state))
        {
            return Results.Ok(new { status = state.Status, billerReference = state.BillerRef, reason = state.Reason });
        }

        return Results.Ok(new { status = "not_found", billerReference = (string?)null, reason = "Payment reference not found." });
    });
}

if (mode is "ALL" or "AQUACO")
{
    app.MapPost("/soap/inquire", async (HttpRequest req) =>
    {
        using var reader = new StreamReader(req.Body, Encoding.UTF8);
        var xml = await reader.ReadToEndAsync();
        var doc = XDocument.Parse(xml);
        var values = doc.Descendants("Field").Select(x => x.Value).ToList();

        var responseXml = values.Contains("0000")
            ? new XDocument(new XElement("AquaCoInquiryResponse",
                new XElement("Status", "ERROR"),
                new XElement("ErrorCode", "AQUA_INVALID_METER")))
            : new XDocument(new XElement("AquaCoInquiryResponse",
                new XElement("Status", "OK"),
                new XElement("BillAmount", "350.00")));

        return Results.Content(responseXml.ToString(SaveOptions.DisableFormatting), "application/xml");
    });

    app.MapPost("/soap/pay", async (HttpRequest req, CancellationToken ct) =>
    {
        using var reader = new StreamReader(req.Body, Encoding.UTF8);
        var xml = await reader.ReadToEndAsync(ct);
        var doc = XDocument.Parse(xml);
        var refText = doc.Root?.Element("TransactionRef")?.Value;
        Guid.TryParse(refText, out var reference);
        var values = doc.Descendants("Field").Select(x => x.Value).ToList();

        if (values.Contains("2222"))
        {
            aquaPayments[reference] = ("PAID", $"AQUA-{reference:N}", null);
            await Task.Delay(electroDelayMs, ct);
        }
        else
        {
            await Task.Delay(aquaDelayMs, ct); // AquaCo takes 2-4s (§2.4).
        }

        XDocument responseXml;
        if (values.Contains("1111"))
        {
            aquaPayments[reference] = ("REFUSED", null, "AQUA_INVALID_METER");
            responseXml = new XDocument(new XElement("AquaCoPayResponse",
                new XElement("Result", "REFUSED"),
                new XElement("ErrorCode", "AQUA_INVALID_METER")));
        }
        else if (values.Contains("OVER"))
        {
            aquaPayments[reference] = ("REFUSED", null, "AQUA_OVERPAYMENT");
            responseXml = new XDocument(new XElement("AquaCoPayResponse",
                new XElement("Result", "REFUSED"),
                new XElement("ErrorCode", "AQUA_OVERPAYMENT")));
        }
        else if (values.Contains("9999"))
        {
            aquaPayments[reference] = ("REFUSED", null, "AQUA_UNKNOWN_99");
            responseXml = new XDocument(new XElement("AquaCoPayResponse",
                new XElement("Result", "REFUSED"),
                new XElement("ErrorCode", "AQUA_UNKNOWN_99")));
        }
        else
        {
            var receipt = $"AQUA-{reference:N}";
            aquaPayments[reference] = ("PAID", receipt, null);
            responseXml = new XDocument(new XElement("AquaCoPayResponse",
                new XElement("Result", "PAID"),
                new XElement("ReceiptNo", receipt)));
        }

        return Results.Content(responseXml.ToString(SaveOptions.DisableFormatting), "application/xml");
    });

    app.MapPost("/soap/status", async (HttpRequest req) =>
    {
        using var reader = new StreamReader(req.Body, Encoding.UTF8);
        var xml = await reader.ReadToEndAsync();
        var doc = XDocument.Parse(xml);
        Guid.TryParse(doc.Root?.Element("TransactionRef")?.Value, out var reference);

        var responseXml = aquaPayments.TryGetValue(reference, out var state)
            ? new XDocument(new XElement("AquaCoStatusResponse",
                new XElement("Result", state.Result),
                state.ReceiptNo is null ? null : new XElement("ReceiptNo", state.ReceiptNo),
                state.ErrorCode is null ? null : new XElement("ErrorCode", state.ErrorCode)))
            : new XDocument(new XElement("AquaCoStatusResponse",
                new XElement("Result", "NOT_FOUND")));

        return Results.Content(responseXml.ToString(SaveOptions.DisableFormatting), "application/xml");
    });
}

if (mode is "ALL" or "TOPUPNET")
{
    app.MapPost("/api/topup", async (HttpRequest req, IHttpClientFactory httpFactory) =>
    {
        var body = await JsonSerializer.DeserializeAsync<TopUpDto>(req.Body, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        if (body is null)
        {
            return Results.BadRequest();
        }

        var txId = $"TOP-{body.Reference:N}";
        var values = body.InputValues?.Values.ToArray() ?? [];
        var callbackStatus = values.Contains("1111") ? "failed" : "success";
        topUpPayments[body.Reference] = ("pending", txId, null);

        if (!values.Contains("2222") && !string.IsNullOrWhiteSpace(body.CallbackUrl))
        {
            _ = Task.Run(async () =>
            {
                await Task.Delay(topUpDelayMs);
                topUpPayments[body.Reference] = (callbackStatus, txId, callbackStatus == "failed" ? "Mobile number unreachable." : null);
                try
                {
                    using var client = httpFactory.CreateClient();
                    await client.PostAsJsonAsync(body.CallbackUrl, new { reference = body.Reference.ToString(), status = callbackStatus });
                }
                catch
                {
                    // PayLink re-query / reconciliation handles unreachable callbacks.
                }
            });
        }

        return Results.Ok(new { status = "accepted", transactionId = txId, reason = (string?)null });
    });

    app.MapGet("/api/topup/{reference:guid}/status", (Guid reference) =>
    {
        if (topUpPayments.TryGetValue(reference, out var state))
        {
            return Results.Ok(new { status = state.Status, transactionId = state.TxId, reason = state.Reason });
        }

        return Results.Ok(new { status = "not_found", transactionId = (string?)null, reason = "Top-up reference not found." });
    });
}

app.Run();

sealed record ElectroInquiryDto(Guid ServiceId, Dictionary<string, string>? InputValues);
sealed record ElectroPayDto(Guid Reference, Guid ServiceId, decimal Amount, Dictionary<string, string>? InputValues);
sealed record TopUpDto(Guid Reference, Guid ServiceId, decimal Amount, Dictionary<string, string>? InputValues, string? CallbackUrl);
