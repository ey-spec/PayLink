namespace PayLink.Api.Modules.Payments.Domain;

public enum PaymentState
{
    Initiated, FundsHeld, SentToBiller, Completed, Failed, Unknown, Rejected, Refunded
}