namespace PayLink.Api.Modules.Accounts.Domain;

public enum LedgerEntryType
{
    TopUp,
    Hold,
    Release,
    Charge,
    FeeIncome,
    Commission,
    Refund
}