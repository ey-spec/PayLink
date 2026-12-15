namespace PayLink.Api.Modules.Reconciliation.Domain;

public enum DifferenceType
{
    Matched, MissingInPaylink, MissingInFile, AmountDifferent, StateConflict
}