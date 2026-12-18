// Logical purpose: Unit tests for the State pattern of the payment life cycle (no database).
// Business purpose: Proves that ONLY the transitions of brief §2.5 are allowed and that final states refuse
//                   every change (FR-11, US-18, §2.7 case 6).

using PayLink.Api.Modules.Payments.Domain;

public class PaymentStateTests
{
    private static readonly HashSet<(PaymentState, PaymentState)> Legal = new()
    {
        (PaymentState.Initiated, PaymentState.FundsHeld),
        (PaymentState.Initiated, PaymentState.Rejected),
        (PaymentState.FundsHeld, PaymentState.SentToBiller),
        (PaymentState.SentToBiller, PaymentState.Completed),
        (PaymentState.SentToBiller, PaymentState.Failed),
        (PaymentState.SentToBiller, PaymentState.Unknown),
        (PaymentState.Unknown, PaymentState.Completed),
        (PaymentState.Unknown, PaymentState.Failed),
        (PaymentState.Failed, PaymentState.Refunded)
    };

    [Fact]
    public void Every_pair_of_states_matches_the_brief_table()
    {
        foreach (var from in Enum.GetValues<PaymentState>())
        {
            foreach (var to in Enum.GetValues<PaymentState>())
            {
                var allowed = PaymentStateBase.For(from).CanMoveTo(to);
                Assert.Equal(Legal.Contains((from, to)), allowed);
            }
        }
    }

    [Fact]
    public void Completed_Rejected_and_Refunded_are_final()
    {
        Assert.True(PaymentStateBase.For(PaymentState.Completed).IsFinal);
        Assert.True(PaymentStateBase.For(PaymentState.Rejected).IsFinal);
        Assert.True(PaymentStateBase.For(PaymentState.Refunded).IsFinal);
        Assert.False(PaymentStateBase.For(PaymentState.Failed).IsFinal);
    }

    [Fact]
    public void Happy_path_records_a_state_change_for_each_move()
    {
        var payment = new Payment(Guid.NewGuid(), null, Guid.NewGuid(), null, 350.00m, 2.50m);

        var change = payment.TransitionTo(PaymentState.FundsHeld, "funds held");

        Assert.Equal(PaymentState.FundsHeld, payment.State);
        Assert.Equal(PaymentState.Initiated, change.FromState);
        Assert.Equal(PaymentState.FundsHeld, change.ToState);
    }

    [Fact]
    public void Illegal_move_throws_and_leaves_the_state_unchanged()
    {
        var payment = new Payment(Guid.NewGuid(), null, Guid.NewGuid(), null, 350.00m, 2.50m);

        Assert.Throws<InvalidPaymentTransitionException>(() => payment.TransitionTo(PaymentState.Completed, "skip"));
        Assert.Equal(PaymentState.Initiated, payment.State);
    }

    [Fact]
    public void A_completed_payment_refuses_a_second_completion()
    {
        var payment = new Payment(Guid.NewGuid(), null, Guid.NewGuid(), null, 350.00m, 2.50m);
        payment.TransitionTo(PaymentState.FundsHeld, "a");
        payment.TransitionTo(PaymentState.SentToBiller, "b");
        payment.TransitionTo(PaymentState.Completed, "c");

        // This is the duplicate-callback protection of D-9.
        Assert.Throws<InvalidPaymentTransitionException>(() => payment.TransitionTo(PaymentState.Completed, "again"));
    }
}