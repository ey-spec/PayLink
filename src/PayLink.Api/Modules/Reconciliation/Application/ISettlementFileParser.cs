// Logical purpose: STRATEGY pattern for parsing biller settlement files (CSV, JSON, or future formats).
// Business purpose: Different billers can send settlement files in different formats (FR-26, US-33).
//                   Adding a new format only requires registering another ISettlementFileParser.

using System.Globalization;
using System.Text.Json;

namespace PayLink.Api.Modules.Reconciliation.Application;

public sealed record ParsedSettlementLine(string Reference, decimal Amount, string BillerStatus);

public interface ISettlementFileParser
{
    string Format { get; }
    bool TryParse(string content, out IReadOnlyList<ParsedSettlementLine> lines, out string? error);
}

// Parses CSV lines: reference,amount,status (optional header row "reference,amount,status").
public sealed class CsvSettlementFileParser : ISettlementFileParser
{
    public string Format => "csv";

    public bool TryParse(string content, out IReadOnlyList<ParsedSettlementLine> lines, out string? error)
    {
        var result = new List<ParsedSettlementLine>();
        var rawLines = content.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (rawLines.Length == 0)
        {
            lines = [];
            error = "Settlement file content is empty.";
            return false;
        }

        var startIndex = 0;
        if (rawLines[0].StartsWith("reference", StringComparison.OrdinalIgnoreCase))
        {
            startIndex = 1;
        }

        if (startIndex >= rawLines.Length)
        {
            lines = [];
            error = "Settlement file contains a header only and no entries.";
            return false;
        }

        for (var i = startIndex; i < rawLines.Length; i++)
        {
            var parts = rawLines[i].Split(',', StringSplitOptions.TrimEntries);
            if (parts.Length != 3 ||
                string.IsNullOrWhiteSpace(parts[0]) ||
                !decimal.TryParse(parts[1], NumberStyles.Number, CultureInfo.InvariantCulture, out var amount) ||
                amount <= 0m ||
                string.IsNullOrWhiteSpace(parts[2]))
            {
                lines = [];
                error = $"Malformed CSV row at line {i + 1}: expected 'reference,amount,status'.";
                return false;
            }

            result.Add(new ParsedSettlementLine(parts[0], decimal.Round(amount, 2), parts[2].ToLowerInvariant()));
        }

        lines = result;
        error = null;
        return true;
    }
}

// Parses JSON array of { "reference": "...", "amount": 100.00, "status": "paid" }.
public sealed class JsonSettlementFileParser : ISettlementFileParser
{
    public string Format => "json";

    private sealed record JsonLine(string? Reference, decimal? Amount, string? Status);

    public bool TryParse(string content, out IReadOnlyList<ParsedSettlementLine> lines, out string? error)
    {
        try
        {
            var items = JsonSerializer.Deserialize<List<JsonLine>>(content, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });

            if (items is null || items.Count == 0)
            {
                lines = [];
                error = "Settlement JSON must be a non-empty array.";
                return false;
            }

            var result = new List<ParsedSettlementLine>(items.Count);
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (string.IsNullOrWhiteSpace(item.Reference) ||
                    item.Amount is null or <= 0m ||
                    string.IsNullOrWhiteSpace(item.Status))
                {
                    lines = [];
                    error = $"Malformed JSON entry at index {i}: reference, positive amount, and status are required.";
                    return false;
                }

                result.Add(new ParsedSettlementLine(
                    item.Reference.Trim(),
                    decimal.Round(item.Amount.Value, 2),
                    item.Status.Trim().ToLowerInvariant()));
            }

            lines = result;
            error = null;
            return true;
        }
        catch (JsonException ex)
        {
            lines = [];
            error = $"Invalid JSON settlement file: {ex.Message}";
            return false;
        }
    }
}
