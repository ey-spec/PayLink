// Logical purpose: The STATE pattern for the payment life cycle. One small class per state, each knowing only
//                  which states it may move to. (Several tiny classes share one file to keep the folder short.)
// Business purpose: Allows ONLY the transitions of brief §2.5 (FR-11, US-18). Completed, Rejected and Refunded have
//                   no way out, which is also what makes a duplicate TopUpNet "success" harmless (§2.7 case 6, D-9).

namespace PayLink.Api.Modules.Payments.Domain;

public sealed class InvalidPaymentTransitionException : Exception
{
    public InvalidPaymentTransitionException(PaymentState from, PaymentState to)
        : base($"A payment cannot move from {from} to {to}.")
    {
        From = from;
        To = to;
    }

    public PaymentState From { get; }
    public PaymentState To { get; }
}

public abstract class PaymentStateBase
{
    public abstract PaymentState State { get; }
    protected abstract PaymentState[] Allowed { get; }

    public bool CanMoveTo(PaymentState next) => Array.IndexOf(Allowed, next) >= 0;
    public bool IsFinal => Allowed.Length == 0;

    // Maps the stored enum to its state object. The enum stays the database format; the classes hold the rules.
    public static PaymentStateBase For(PaymentState state) => state switch
    {
        PaymentState.Initiated => new InitiatedState(),
        PaymentState.FundsHeld => new FundsHeldState(),
        PaymentState.SentToBiller => new SentToBillerState(),
        PaymentState.Unknown => new UnknownState(),
        PaymentState.Failed => new FailedState(),
        PaymentState.Completed => new CompletedState(),
        PaymentState.Rejected => new RejectedState(),
        PaymentState.Refunded => new RefundedState(),
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown payment state.")
    };
}

public sealed class InitiatedState : PaymentStateBase
{
    public override PaymentState State => PaymentState.Initiated;
    protected override PaymentState[] Allowed => [PaymentState.FundsHeld, PaymentState.Rejected];
}

public sealed class FundsHeldState : PaymentStateBase
{
    public override PaymentState State => PaymentState.FundsHeld;
    protected override PaymentState[] Allowed => [PaymentState.SentToBiller];
}

public sealed class SentToBillerState : PaymentStateBase
{
    public override PaymentState State => PaymentState.SentToBiller;
    protected override PaymentState[] Allowed => [PaymentState.Completed, PaymentState.Failed, PaymentState.Unknown];
}

// Never refunded automatically: it can only become Completed or Failed once the system is sure (§2.5, D-19).
public sealed class UnknownState : PaymentStateBase
{
    public override PaymentState State => PaymentState.Unknown;
    protected override PaymentState[] Allowed => [PaymentState.Completed, PaymentState.Failed];
}

public sealed class FailedState : PaymentStateBase
{
    public override PaymentState State => PaymentState.Failed;
    protected override PaymentState[] Allowed => [PaymentState.Refunded];
}

// Final states: no way out.
public sealed class CompletedState : PaymentStateBase
{
    public override PaymentState State => PaymentState.Completed;
    protected override PaymentState[] Allowed => [];
}

public sealed class RejectedState : PaymentStateBase
{
    public override PaymentState State => PaymentState.Rejected;
    protected override PaymentState[] Allowed => [];
}

public sealed class RefundedState : PaymentStateBase
{
    public override PaymentState State => PaymentState.Refunded;
    protected override PaymentState[] Allowed => [];
}