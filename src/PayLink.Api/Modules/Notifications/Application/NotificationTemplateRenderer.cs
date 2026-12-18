// Logical purpose: Pure template mapping and placeholder rendering for payment notifications (no database).
// Business purpose: Keeps message text out of Payment Processing (US-31). Templates live in notification_templates
//                   with sensible defaults if a row has not been seeded yet.

using System.Globalization;
using PayLink.Api.Modules.Payments.Application.Events;

namespace PayLink.Api.Modules.Notifications.Application;

public sealed record NotificationTemplateSpec(string Code, string DefaultText);

public static class NotificationTemplateRenderer
{
    public const string PaymentCompletedCode = "PAYMENT_COMPLETED";
    public const string PaymentFailedCode = "PAYMENT_FAILED";
    public const string PaymentUnknownCode = "PAYMENT_UNKNOWN";

    public static NotificationTemplateSpec? SpecFor(PaymentEvent paymentEvent) => paymentEvent switch
    {
        PaymentCompleted => new NotificationTemplateSpec(
            PaymentCompletedCode,
            "PayLink: Your {Biller} payment of {Amount} EGP (fee {Fee} EGP) is completed. Ref: {Reference}."),
        PaymentFailed => new NotificationTemplateSpec(
            PaymentFailedCode,
            "PayLink: Your {Biller} payment failed ({Reason}). Funds were released to your wallet. Ref: {Reference}."),
        PaymentUnknown => new NotificationTemplateSpec(
            PaymentUnknownCode,
            "PayLink: Your {Biller} payment is being processed. We will update you shortly. Ref: {Reference}."),
        _ => null
    };

    public static string Render(string templateText, PaymentEvent paymentEvent, string billerName)
    {
        var amount = paymentEvent is PaymentCompleted c
            ? c.Amount.ToString("0.00", CultureInfo.InvariantCulture)
            : string.Empty;
        var fee = paymentEvent is PaymentCompleted cf
            ? cf.Fee.ToString("0.00", CultureInfo.InvariantCulture)
            : string.Empty;
        var reason = paymentEvent is PaymentFailed f ? f.Reason : string.Empty;

        return templateText
            .Replace("{Biller}", billerName, StringComparison.OrdinalIgnoreCase)
            .Replace("{Reference}", paymentEvent.Reference.ToString(), StringComparison.OrdinalIgnoreCase)
            .Replace("{Amount}", amount, StringComparison.OrdinalIgnoreCase)
            .Replace("{Fee}", fee, StringComparison.OrdinalIgnoreCase)
            .Replace("{Reason}", reason, StringComparison.OrdinalIgnoreCase);
    }
}
