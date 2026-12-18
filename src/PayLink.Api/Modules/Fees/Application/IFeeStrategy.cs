// Logical purpose: The Strategy interface. One implementation per fee rule type.
// Business purpose: A new fee rule type = one new class, no edits to a big switch (FR-16, US-11).

using System.Text.Json;
using PayLink.Api.Modules.Fees.Domain;

namespace PayLink.Api.Modules.Fees.Application;

public interface IFeeStrategy
{
    // Which fee_rules.type value this strategy handles.
    FeeRuleType Type { get; }

    // 'parameters' is the fee_rules.params JSON, so the numbers live in the database, not in code (§2.6).
    decimal Calculate(decimal amount, JsonElement parameters);
}