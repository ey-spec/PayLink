// Logical purpose: Automated test for §2.7 Hard Case 6 (TopUpNet sends duplicate "success" callbacks).
// Business purpose: Proves FR-14, US-27, D-9, D-23: the first "success" completes the payment and credits
//                   commission once; the second "success" is refused by the State pattern, ignored, and logged.

using PayLink.Api.Modules.BillerIntegration.Domain;
using PayLink.Api.Modules.Fees.Application;
using PayLink.Api.Modules.Fees.Domain;
using PayLink.Api.Modules.Payments.Domain;

namespace PayLink.Tests.HardCases;

public class HardCase06_DuplicateTopUpNetCallbackTests
{
    [Fact]
    public void Duplicate_topupnet_success_callback_completes_once_and_logs_duplicate_ignored()
    {
        var agentId = Guid.NewGuid();
        var payment = new Payment(Guid.NewGuid(), agentId, Guid.NewGuid(), null, 100.00m, 1.50m);
        payment.TransitionTo(PaymentState.FundsHeld, "Funds held");
        payment.TransitionTo(PaymentState.SentToBiller, "TopUpNet accepted");

        var callbacks = new List<BillerCallback>();
        var commissions = new List<Commission>();

        CallbackOutcome HandleCallback(string status)
        {
            try
            {
                if (status == "success")
                {
                    payment.TransitionTo(PaymentState.Completed, "TopUpNet callback confirmed payment.");
                    var commissionAmount = CommissionCalculator.Calculate(payment.Fee, 0.40m);
                    commissions.Add(new Commission(payment.Id, agentId, commissionAmount));
                }

                callbacks.Add(new BillerCallback(payment.Id, payment.Reference.ToString(), "{\"status\":\"success\"}", CallbackOutcome.Processed));
                return CallbackOutcome.Processed;
            }
            catch (InvalidPaymentTransitionException)
            {
                callbacks.Add(new BillerCallback(payment.Id, payment.Reference.ToString(), "{\"status\":\"success\"}", CallbackOutcome.DuplicateIgnored));
                return CallbackOutcome.DuplicateIgnored;
            }
        }

        var firstOutcome = HandleCallback("success");
        var secondOutcome = HandleCallback("success");

        Assert.Equal(CallbackOutcome.Processed, firstOutcome);
        Assert.Equal(CallbackOutcome.DuplicateIgnored, secondOutcome);
        Assert.Equal(PaymentState.Completed, payment.State);
        Assert.Single(commissions);
        Assert.Equal(0.60m, commissions[0].Amount);
        Assert.Equal([CallbackOutcome.Processed, CallbackOutcome.DuplicateIgnored], callbacks.Select(c => c.Outcome).ToArray());
    }
}
