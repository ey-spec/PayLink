namespace PayLink.Api.Modules.Fees.Domain;

public class Promotion
{
    public Guid Id { get; private set; }
    public Guid BillerId { get; private set; }
    public DateOnly StartDate { get; private set; }
    public DateOnly EndDate { get; private set; }

    private Promotion() { }

    public Promotion(Guid billerId, DateOnly startDate, DateOnly endDate)
    {
        Id = Guid.NewGuid();
        BillerId = billerId;
        StartDate = startDate;
        EndDate = endDate;
    }
}