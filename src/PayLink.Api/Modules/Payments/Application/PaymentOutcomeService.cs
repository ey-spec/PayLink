// Logical purpose: Applies the three outcomes of a biller call to a payment: Completed, Failed (then Refunded), Unknown.
// Business purpose: The ONE place where money changes after the hold. The TopUpNet callback, the retry job and the
//                   reconciliation will call these same methods later, so they all behave identically (FR-12, FR-13,
//                   US-14, US-19, D-9). Each method runs in a transaction, locks the payment row, reloads it, uses the
//                   State pattern (a repeat on a final state throws), then publishes the event AFTER the commit.

using Microsoft.EntityFrameworkCore;
using PayLink.Api.Infrastructure.Persistence;
using PayLink.Api.Modules.Accounts.Application;
using PayLink.Api.Modules.Accounts.Domain;
using PayLink.Api.Modules.Fees.Application;
using PayLink.Api.Modules.Fees.Domain;
using PayLink.Api.Modules.Payments.Application.Events;
using PayLink.Api.Modules.Payments.Domain;

namespace PayLink.Api.Modules.Payments.Application;

public sealed class PaymentOutcomeService
{
    private readonly PayLinkDbContext _db;
    private readonly SystemAccountProvider _system;
    private readonly IPaymentEventPublisher _publisher;

    public PaymentOutcomeService(PayLinkDbContext db, SystemAccountProvider system, IPaymentEventPublisher publisher)
    {
        _db = db;
        _system = system;
        _publisher = publisher;
    }

    // Biller confirmed: hold becomes a final charge, fee income and commission are recorded once (US-14, D-9).
    public async Task CompleteAsync(Payment payment, string reason, CancellationToken cancellationToken)
    {
        var settings = await PaymentSettings.LoadAsync(_db, cancellationToken);
        var (system, systemWallet) = await _system.GetAsync(cancellationToken);

        await using var tx = await _db.Database.BeginTransactionAsync(cancellationToken);
        await LockAndReloadAsync(payment, cancellationToken);

        // State pattern: throws if the payment is already final, which is how a duplicate "success" is refused.
        _db.Add(payment.TransitionTo(PaymentState.Completed, reason));

        var customerWalletId = await WalletIdAsync(payment.CustomerId, cancellationToken);
        PaymentLedger.Add(_db, system.Id, customerWalletId, payment.Id, LedgerEntryType.Charge,
            0.00m, -payment.Total, "Hold turned into a final charge.");

        // D-4: the agent gets 40% of the fee and PayLink keeps the rest.
        var commission = payment.AgentId is null
            ? 0.00m
            : CommissionCalculator.Calculate(payment.Fee, settings.AgentCommissionRate);
        var feeIncome = payment.Fee - commission;

        if (feeIncome > 0m)
        {
            PaymentLedger.Add(_db, system.Id, systemWallet.Id, payment.Id, LedgerEntryType.FeeIncome,
                feeIncome, 0.00m, "Service fee earned.");
        }

        if (payment.AgentId is { } agentId)
        {
            // The unique index on commissions.payment_id is the database layer of D-9.
            _db.Add(new Commission(payment.Id, agentId, commission));

            if (commission > 0m)
            {
                var agentWalletId = await WalletIdAsync(agentId, cancellationToken);
                PaymentLedger.Add(_db, system.Id, agentWalletId, payment.Id, LedgerEntryType.Commission,
                    commission, 0.00m, "Agent commission credited.");
            }
        }

        await _db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);

        await _publisher.PublishAsync(
            new PaymentCompleted(payment.Id, payment.CustomerId, payment.Reference, payment.Amount, payment.Fee),
            cancellationToken);
    }

    // Biller refused: release the FULL hold (no fee kept, D-2), then Failed becomes Refunded (§2.5).
    public async Task FailAsync(Payment payment, string reason, CancellationToken cancellationToken)
    {
        var (system, _) = await _system.GetAsync(cancellationToken);

        await using var tx = await _db.Database.BeginTransactionAsync(cancellationToken);
        await LockAndReloadAsync(payment, cancellationToken);

        _db.Add(payment.TransitionTo(PaymentState.Failed, reason));

        var customerWalletId = await WalletIdAsync(payment.CustomerId, cancellationToken);
        PaymentLedger.Add(_db, system.Id, customerWalletId, payment.Id, LedgerEntryType.Release,
            payment.Total, -payment.Total, "Hold released after a failed payment.");

        _db.Add(payment.TransitionTo(PaymentState.Refunded, "Hold released to the customer's wallet."));

        await _db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);

        await _publisher.PublishAsync(
            new PaymentFailed(payment.Id, payment.CustomerId, payment.Reference, reason),
            cancellationToken);
    }

    // No answer: the hold stays. It is never refunded automatically (§2.5, US-18, D-19).
    public async Task MarkUnknownAsync(Payment payment, string reason, CancellationToken cancellationToken)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(cancellationToken);
        await LockAndReloadAsync(payment, cancellationToken);

        _db.Add(payment.TransitionTo(PaymentState.Unknown, reason));

        await _db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);

        await _publisher.PublishAsync(
            new PaymentUnknown(payment.Id, payment.CustomerId, payment.Reference),
            cancellationToken);
    }

    // Two callbacks at the same moment must not both complete the payment. The row lock makes the second one wait,
    // and the reload makes it see the first one's result, so the State pattern then refuses it.
    private async Task LockAndReloadAsync(Payment payment, CancellationToken cancellationToken)
    {
        await _db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM payments WHERE id = {payment.Id} FOR UPDATE", cancellationToken);
        await _db.Entry(payment).ReloadAsync(cancellationToken);
    }

    private Task<Guid> WalletIdAsync(Guid accountId, CancellationToken cancellationToken) =>
        _db.Set<Wallet>()
            .AsNoTracking()
            .Where(w => w.AccountId == accountId)
            .Select(w => w.Id)
            .FirstAsync(cancellationToken);
}