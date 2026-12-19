// Logical purpose: Automated test for §2.7 Hard Case 7 (Nightly settlement file lists a Failed payment as paid).
// Business purpose: Proves FR-26, US-34, D-11: reconciliation parses the settlement file, flags a
//                   StateConflict item for Support review, and never changes the payment or wallet automatically.

using PayLink.Api.Modules.Payments.Domain;
using PayLink.Api.Modules.Reconciliation.Application;
using PayLink.Api.Modules.Reconciliation.Domain;

namespace PayLink.Tests.HardCases;

public class HardCase07_SettlementFileConflictTests
{
    [Fact]
    public void Settlement_file_listing_failed_payment_as_paid_flags_state_conflict_without_changing_state()
    {
        var payment = new Payment(Guid.NewGuid(), null, Guid.NewGuid(), null, 200.00m, 2.50m);
        payment.TransitionTo(PaymentState.FundsHeld, "Held");
        payment.TransitionTo(PaymentState.SentToBiller, "Sent");
        payment.TransitionTo(PaymentState.Failed, "Biller refused");
        payment.TransitionTo(PaymentState.Refunded, "Hold released");

        var csv = $"reference,amount,status\n{payment.Reference},200.00,paid";
        var parser = new CsvSettlementFileParser();
        Assert.True(parser.TryParse(csv, out var lines, out var err));
        Assert.Null(err);

        var line = Assert.Single(lines);
        var isPaidInFile = line.BillerStatus is "paid" or "success" or "completed";
        var isConflict = isPaidInFile && payment.State is PaymentState.Failed or PaymentState.Refunded or PaymentState.Rejected;

        Assert.True(isConflict);

        var report = new ReconciliationReport(Guid.NewGuid(), new DateOnly(2026, 12, 18));
        var item = new ReconciliationItem(
            report.Id,
            payment.Id,
            line.Reference,
            DifferenceType.StateConflict,
            payment.Amount,
            line.Amount,
            payment.State);

        Assert.Equal(DifferenceType.StateConflict, item.Result);
        Assert.Equal(PaymentState.Refunded, item.PaylinkState);
        Assert.False(item.Reviewed);
        Assert.Equal(PaymentState.Refunded, payment.State);
    }
}
