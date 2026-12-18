// Logical purpose: Checks supplied input values (meter number, phone number) against a service's declared fields.
// Business purpose: Only declared fields are kept and each must match its validation pattern, so junk never reaches
//                   a biller or the database (FR-7, US-08). Used for payments without a bill inquiry.

using System.Text.RegularExpressions;
using PayLink.Api.Modules.Catalog.Domain;

namespace PayLink.Api.Modules.Catalog.Application;

public static class InputFieldValidator
{
    // Returns the cleaned values, or an error message when a field is missing or invalid.
    public static (Dictionary<string, string>? Cleaned, string? Error) Validate(
        IEnumerable<InputField> fields,
        IReadOnlyDictionary<string, string>? supplied)
    {
        var cleaned = new Dictionary<string, string>();
        foreach (var field in fields)
        {
            string? raw = null;
            supplied?.TryGetValue(field.Name, out raw);
            var value = raw?.Trim() ?? string.Empty;

            if (value.Length == 0 || !Matches(value, field.ValidationPattern))
            {
                return (null, $"'{field.Label}' is missing or invalid.");
            }

            cleaned[field.Name] = value;
        }

        return (cleaned, null);
    }

    // Admin-supplied regex: a time limit stops a bad pattern from hanging the server.
    private static bool Matches(string value, string pattern)
    {
        if (string.IsNullOrEmpty(pattern))
        {
            return true;
        }

        try
        {
            return Regex.IsMatch(value, pattern, RegexOptions.None, TimeSpan.FromMilliseconds(100));
        }
        catch (Exception ex) when (ex is RegexMatchTimeoutException or ArgumentException)
        {
            return false;
        }
    }
}