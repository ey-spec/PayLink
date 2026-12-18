// Logical purpose: Looks up the fee rule and promotion for a service and returns the fee for an amount.
// Business purpose: Used when a payment has NO bill inquiry (TopUpNet, NetCo) so the fee still comes from the
//                   same Strategy rules as an inquiry (FR-16). Returns null when no fee rule exists.
//                   NOTE: InquiriesController repeats this logic. You can switch it to this service in a refactor commit.

using Microsoft.EntityFrameworkCore;
using PayLink.Api.Infrastructure.Persistence;
using PayLink.Api.Infrastructure.Time;
using PayLink.Api.Modules.Fees.Domain;

namespace PayLink.Api.Modules.Fees.Application;

public sealed class FeeQuoteService
{
    private readonly PayLinkDbContext _db;
    private readonly FeeCalculator _calculator;

    public FeeQuoteService(PayLinkDbContext db, FeeCalculator calculator)
    {
        _db = db;
        _calculator = calculator;
    }

    public async Task<decimal?> QuoteAsync(Guid serviceId, Guid billerId, decimal amount, CancellationToken cancellationToken)
    {
        var rule = await _db.Set<FeeRule>()
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.BillerServiceId == serviceId, cancellationToken);
        if (rule is null)
        {
            return null;
        }

        var today = CairoDay.Today(DateTime.UtcNow);
        var promotionActive = await _db.Set<Promotion>()
            .AnyAsync(p => p.BillerId == billerId && p.StartDate <= today && p.EndDate >= today, cancellationToken);

        return _calculator.Calculate(rule, amount, promotionActive);
    }
}