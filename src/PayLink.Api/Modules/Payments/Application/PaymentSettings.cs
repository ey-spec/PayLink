// Logical purpose: Reads the payment rules from config_settings, with the brief's values as defaults.
// Business purpose: Limits, timeouts and rates live in configuration, not in code (§2.6, FR-24).
//                   An admin change applies to the next payment without a redeploy.

using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PayLink.Api.Infrastructure.Persistence;
using PayLink.Api.Modules.Fees.Domain;

namespace PayLink.Api.Modules.Payments.Application;

public sealed record PaymentSettings(
    decimal DailyLimitBasic,
    decimal DailyLimitVerified,
    decimal SinglePaymentMin,
    decimal SinglePaymentMax,
    int BillerTimeoutSeconds,
    decimal AgentCommissionRate,
    int VelocityMaxPayments,
    int VelocityWindowSeconds,
    int VelocityBlockMinutes,
    int SettlementSafetyMarginMinutes)
{
    public static async Task<PaymentSettings> LoadAsync(PayLinkDbContext db, CancellationToken cancellationToken)
    {
        var rows = await db.Set<ConfigSetting>()
            .AsNoTracking()
            .ToDictionaryAsync(s => s.Key, s => s.Value, StringComparer.OrdinalIgnoreCase, cancellationToken);

        decimal D(string key, decimal fallback) =>
            rows.TryGetValue(key, out var v) && decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out var d)
                ? d : fallback;

        int I(string key, int fallback) =>
            rows.TryGetValue(key, out var v) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) && i > 0
                ? i : fallback;

        return new PaymentSettings(
            DailyLimitBasic: D("DailyLimitBasic", 5000.00m),
            DailyLimitVerified: D("DailyLimitVerified", 30000.00m),
            SinglePaymentMin: D("SinglePaymentMin", 5.00m),
            SinglePaymentMax: D("SinglePaymentMax", 10000.00m),
            BillerTimeoutSeconds: I("BillerTimeoutSeconds", 10),
            AgentCommissionRate: D("AgentCommissionRate", 0.40m),
            VelocityMaxPayments: I("VelocityMaxPayments", 5),
            VelocityWindowSeconds: I("VelocityWindowSeconds", 60),
            VelocityBlockMinutes: I("VelocityBlockMinutes", 10),
            SettlementSafetyMarginMinutes: I("SettlementSafetyMarginMinutes", 30));
    }
}