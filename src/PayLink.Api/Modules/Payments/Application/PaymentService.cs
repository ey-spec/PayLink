// Logical purpose: The orchestrator of POST /payments. Runs the steps of brief §2.2 in order and returns a result
//                  object that the controller turns into an HTTP response.
// Business purpose: 1 idempotency -> 2 create Initiated -> 3 checks (Chain) -> 4 hold in one transaction ->
//                   5 call the biller (Factory + Adapter) -> outcome (State + Observer). It depends on interfaces
//                   (factory, publisher), never on ElectroCo, AquaCo or an SMS provider (NFR-4, §2.7 case 8).

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using PayLink.Api.Infrastructure.Persistence;
using PayLink.Api.Modules.Accounts.Application;
using PayLink.Api.Modules.Accounts.Domain;
using PayLink.Api.Modules.Audit.Domain;
using PayLink.Api.Modules.BillerIntegration.Application;
using PayLink.Api.Modules.BillerIntegration.Domain;
using PayLink.Api.Modules.Catalog.Application;
using PayLink.Api.Modules.Catalog.Domain;
using PayLink.Api.Modules.Fees.Application;
using PayLink.Api.Modules.Fraud.Domain;
using PayLink.Api.Modules.Payments.Application.Checks;
using PayLink.Api.Modules.Payments.Domain;

namespace PayLink.Api.Modules.Payments.Application;

public enum PayResultKind { Created, Repeated, BadRequest, NotFound, Conflict, Unprocessable, NotImplemented }

public sealed record PayCommand(
    Guid RequesterId,
    bool RequesterIsAgent,
    string? IdempotencyKey,
    Guid? InquiryId,
    Guid? ServiceId,
    decimal? Amount,
    string? CustomerPhone,
    Dictionary<string, string>? InputValues);

public sealed record PayResult(PayResultKind Kind, Payment? Payment = null, string? Reason = null)
{
    public static PayResult Fail(PayResultKind kind, string detail) => new(kind, null, detail);
}

public sealed class PaymentService
{
    private readonly PayLinkDbContext _db;
    private readonly IBillerGatewayFactory _gateways;
    private readonly FeeQuoteService _fees;
    private readonly SystemAccountProvider _system;
    private readonly PaymentOutcomeService _outcomes;
    private readonly ILogger<PaymentService> _logger;

    public PaymentService(
        PayLinkDbContext db,
        IBillerGatewayFactory gateways,
        FeeQuoteService fees,
        SystemAccountProvider system,
        PaymentOutcomeService outcomes,
        ILogger<PaymentService> logger)
    {
        _db = db;
        _gateways = gateways;
        _fees = fees;
        _system = system;
        _outcomes = outcomes;
        _logger = logger;
    }

    public async Task<PayResult> PayAsync(PayCommand cmd, CancellationToken cancellationToken)
    {
        var key = cmd.IdempotencyKey?.Trim() ?? string.Empty;
        if (key.Length == 0 || key.Length > 100)
        {
            return PayResult.Fail(PayResultKind.BadRequest, "The Idempotency-Key header is required (maximum 100 characters).");
        }

        var hash = ComputeHash(cmd);

        // STEP 1: same (account, key) again returns the first result (FR-10, D-15, §2.7 case 1).
        var existing = await _db.Set<IdempotencyRecord>()
            .AsNoTracking()
            .FirstOrDefaultAsync(i => i.AccountId == cmd.RequesterId && i.Key == key, cancellationToken);
        if (existing is not null)
        {
            return await RepeatAsync(existing, hash, cancellationToken);
        }

        // Who pays? Always the CUSTOMER's wallet, also when an agent pays (D-6, D-7).
        Account customer;
        Guid? agentId = null;
        if (cmd.RequesterIsAgent)
        {
            var phone = cmd.CustomerPhone?.Trim() ?? string.Empty;
            if (phone.Length == 0)
            {
                return PayResult.Fail(PayResultKind.BadRequest, "An agent must provide customerPhone.");
            }

            var found = await _db.Set<Account>().AsNoTracking()
                .FirstOrDefaultAsync(a => a.Phone == phone && a.Role == AccountRole.Customer, cancellationToken);
            if (found is null)
            {
                return PayResult.Fail(PayResultKind.NotFound, $"No customer account was found for phone '{phone}'.");
            }

            // Checked now so a completed payment can always credit the commission.
            if (!await _db.Set<Wallet>().AnyAsync(w => w.AccountId == cmd.RequesterId, cancellationToken))
            {
                return PayResult.Fail(PayResultKind.Unprocessable, "The agent has no wallet to receive commission.");
            }

            customer = found;
            agentId = cmd.RequesterId;
        }
        else
        {
            var self = await _db.Set<Account>().AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == cmd.RequesterId, cancellationToken);
            if (self is null)
            {
                return PayResult.Fail(PayResultKind.NotFound, "Account not found.");
            }

            customer = self;
        }

        // Where do the amount and fee come from? A saved inquiry, or the request itself when there is no bill.
        BillInquiry? inquiry = null;
        Guid serviceId;
        var inputs = cmd.InputValues ?? new Dictionary<string, string>();

        if (cmd.InquiryId is { } inquiryId)
        {
            inquiry = await _db.Set<BillInquiry>().AsNoTracking()
                .FirstOrDefaultAsync(i => i.Id == inquiryId && i.AccountId == cmd.RequesterId, cancellationToken);
            if (inquiry is null)
            {
                return PayResult.Fail(PayResultKind.NotFound, "Inquiry not found.");
            }

            if (inquiry.ExpiresAt < DateTime.UtcNow)
            {
                return PayResult.Fail(PayResultKind.Unprocessable, "The inquiry has expired. Please run a new one (pending D-21).");
            }

            if (await _db.Set<Payment>().AnyAsync(p => p.InquiryId == inquiryId, cancellationToken))
            {
                return PayResult.Fail(PayResultKind.Conflict, "This inquiry was already used for a payment.");
            }

            serviceId = inquiry.BillerServiceId;
            inputs = JsonSerializer.Deserialize<Dictionary<string, string>>(inquiry.InputValues) ?? new();
        }
        else
        {
            if (cmd.ServiceId is null || cmd.Amount is null)
            {
                return PayResult.Fail(PayResultKind.BadRequest, "Send an inquiryId, or a serviceId and an amount.");
            }

            if (cmd.Amount <= 0m || decimal.Round(cmd.Amount.Value, 2) != cmd.Amount)
            {
                return PayResult.Fail(PayResultKind.BadRequest, "The amount must be positive with at most 2 decimal places.");
            }

            serviceId = cmd.ServiceId.Value;
        }

        // Service and biller must exist. A DISABLED one is not a 404: it becomes a clear Rejected payment (US-10, US-16).
        var service = await _db.Set<BillerService>().AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == serviceId, cancellationToken);
        var biller = service is null
            ? null
            : await _db.Set<Biller>().AsNoTracking().FirstOrDefaultAsync(b => b.Id == service.BillerId, cancellationToken);
        if (service is null || biller is null)
        {
            return PayResult.Fail(PayResultKind.NotFound, $"Service '{serviceId}' was not found.");
        }

        // FACTORY: the adapter for this biller. This class never names ElectroCo or AquaCo.
        var gateway = _gateways.GetFor(biller.Code);
        if (gateway is null)
        {
            return PayResult.Fail(PayResultKind.NotImplemented, $"No integration is registered for biller '{biller.Code}'.");
        }

        decimal amount;
        decimal fee;
        if (inquiry is not null)
        {
            // US-13 and US-15: the payment uses exactly the amount and fee the customer was shown.
            amount = inquiry.BillAmount;
            fee = inquiry.Fee;
        }
        else
        {
            if (gateway.SupportsInquiry)
            {
                return PayResult.Fail(PayResultKind.BadRequest, "This service has a bill. Run an inquiry and pay with its inquiryId.");
            }

            var fields = await _db.Set<InputField>().AsNoTracking()
                .Where(f => f.BillerServiceId == service.Id).ToListAsync(cancellationToken);
            var (cleaned, error) = InputFieldValidator.Validate(fields, inputs);
            if (cleaned is null)
            {
                return PayResult.Fail(PayResultKind.BadRequest, error ?? "Invalid input.");
            }

            inputs = cleaned;
            amount = cmd.Amount!.Value;

            // STRATEGY: the same fee rules as an inquiry (FR-16).
            var quoted = await _fees.QuoteAsync(service.Id, biller.Id, amount, cancellationToken);
            if (quoted is null)
            {
                return PayResult.Fail(PayResultKind.Unprocessable, "No fee rule is configured for this service.");
            }

            fee = quoted.Value;
        }

        // STEP 2: create the payment as Initiated with its unique reference, together with the idempotency record.
        var payment = new Payment(customer.Id, agentId, service.Id, inquiry?.Id, amount, fee);
        _db.Add(payment);
        _db.Add(new IdempotencyRecord(cmd.RequesterId, key, hash, payment.Id));

        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two identical requests at the same moment: the database let only one in (US-17).
            // Every earlier query used AsNoTracking, so clearing the tracker only drops the two rows above.
            _db.ChangeTracker.Clear();
            var winner = await _db.Set<IdempotencyRecord>().AsNoTracking()
                .FirstOrDefaultAsync(i => i.AccountId == cmd.RequesterId && i.Key == key, cancellationToken);

            return winner is not null
                ? await RepeatAsync(winner, hash, cancellationToken)
                : PayResult.Fail(PayResultKind.Conflict, "This inquiry was already used for a payment.");
        }

        // From here money may move. The client disconnecting must NOT leave a payment half done,
        // so the rest of the work ignores the request's cancellation token.
        return await ProcessAsync(payment, customer, service, biller, gateway, inputs);
    }

    private async Task<PayResult> ProcessAsync(
        Payment payment, Account customer, BillerService service, Biller biller, IBillerGateway gateway,
        Dictionary<string, string> inputs)
    {
        var done = CancellationToken.None;
        var settings = await PaymentSettings.LoadAsync(_db, done);
        var now = DateTime.UtcNow;

        // Load every number the rules need, once.
        var accountIds = payment.AgentId is { } agent
            ? new List<Guid> { payment.CustomerId, agent }
            : new List<Guid> { payment.CustomerId };

        var activeBlock = await _db.Set<AccountBlock>().AsNoTracking()
            .Where(b => accountIds.Contains(b.AccountId) && b.LiftedAt == null && (b.Until == null || b.Until > now))
            .Select(b => (BlockType?)b.Type)
            .FirstOrDefaultAsync(done);

        var windowStart = now.AddSeconds(-settings.VelocityWindowSeconds);
        var recent = await _db.Set<Payment>().AsNoTracking()
            .CountAsync(p => p.CustomerId == payment.CustomerId && p.Id != payment.Id && p.CreatedAt >= windowStart, done);

        var dailyTotal = await PaymentLimitQueries.GetDailyTotalAsync(_db, payment.CustomerId, now, done);

        var context = new PaymentCheckContext(
            Amount: payment.Amount,
            ActiveBlock: activeBlock,
            RecentPaymentCount: recent,
            VelocityMaxPayments: settings.VelocityMaxPayments,
            SingleMin: settings.SinglePaymentMin,
            SingleMax: settings.SinglePaymentMax,
            ServiceMin: service.MinAmount,
            ServiceMax: service.MaxAmount,
            DailyTotalSoFar: dailyTotal,
            DailyLimit: customer.Level == VerificationLevel.Verified ? settings.DailyLimitVerified : settings.DailyLimitBasic,
            BillerActive: biller.Active && service.Active);

        // STEP 3: CHAIN OF RESPONSIBILITY.
        var verdict = PaymentCheckChain.Build().Handle(context);
        if (!verdict.Passed)
        {
            if (verdict.PlaceVelocityBlock)
            {
                // Block goes on the CUSTOMER's account, so a busy agent is never blocked (D-10, D-16).
                var (system, _) = await _system.GetAsync(done);
                var block = new AccountBlock(payment.CustomerId, system.Id, BlockType.TemporaryVelocity,
                    verdict.Reason!, now.AddMinutes(settings.VelocityBlockMinutes));
                _db.Add(block);
                _db.Add(new AuditRecord(system.Id, "VelocityBlockPlaced", nameof(AccountBlock), block.Id,
                    null, block.Type.ToString(), verdict.Reason!));
            }

            _db.Add(payment.TransitionTo(PaymentState.Rejected, verdict.Reason!));
            await _db.SaveChangesAsync(done);
            return new PayResult(PayResultKind.Created, payment, verdict.Reason);
        }

        // STEP 4: check the limit and the balance again, and hold the total, in ONE transaction.
        var rejection = await HoldAsync(payment, context, done);
        if (rejection is not null)
        {
            return new PayResult(PayResultKind.Created, payment, rejection);
        }

        // STEP 5: persist SentToBiller BEFORE the call, so a crash leaves a visible state, then call the biller.
        _db.Add(payment.TransitionTo(PaymentState.SentToBiller, "Request sent to the biller."));
        await _db.SaveChangesAsync(done);

        var request = new BillerPayRequest(payment.Reference, service.Id, payment.Amount, inputs);
        BillerPayResult result;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(settings.BillerTimeoutSeconds));
            result = await gateway.PayAsync(request, timeout.Token);
        }
        catch (Exception ex)
        {
            // Timeout OR any error: we do not know if the biller got the money, so it is Unknown, never Failed (§2.5, D-19).
            _logger.LogWarning(ex, "Biller {Biller} did not answer payment {Payment}.", biller.Code, payment.Id);
            result = BillerPayResult.TimedOut(JsonSerializer.Serialize(request), "No answer from the biller in time.");
        }

        _db.Add(new BillerCall(payment.Id, biller.Id, 1, result.Status, result.RawRequest, result.RawResponse, result.BillerReference));
        await _db.SaveChangesAsync(done);

        string? reason;
        switch (result.Status)
        {
            case BillerCallStatus.Confirmed:
                await _outcomes.CompleteAsync(payment, "The biller confirmed the payment.", done);
                reason = null;
                break;

            case BillerCallStatus.Refused:
                reason = result.FailureReason ?? "The biller refused the payment.";
                await _outcomes.FailAsync(payment, reason, done);
                break;

            case BillerCallStatus.AcceptedPending:
                // TopUpNet: stays SentToBiller and waits for the callback (US-27).
                reason = "Accepted by the biller. Waiting for its confirmation.";
                break;

            default:
                reason = "Your payment is being processed.";
                await _outcomes.MarkUnknownAsync(payment, "No answer from the biller within the timeout.", done);
                break;
        }

        return new PayResult(PayResultKind.Created, payment, reason);
    }

    // The real guard for §2.7 case 4: the wallet row is locked, so two payments from one wallet run one after the other.
    // Returns the rejection reason, or null when the funds are held.
    private async Task<string?> HoldAsync(Payment payment, PaymentCheckContext context, CancellationToken cancellationToken)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(cancellationToken);

        var walletId = await _db.Set<Wallet>().AsNoTracking()
            .Where(w => w.AccountId == payment.CustomerId)
            .Select(w => (Guid?)w.Id)
            .FirstOrDefaultAsync(cancellationToken);

        string? rejection = null;
        if (walletId is null)
        {
            rejection = "The customer has no wallet.";
        }
        else
        {
            await _db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM wallets WHERE id = {walletId.Value} FOR UPDATE", cancellationToken);

            // Read AFTER the lock, so we see everything the previous payment committed.
            var (available, _) = await WalletBalanceQueries.GetBalanceAsync(_db, walletId.Value, cancellationToken);
            var dailyTotal = await PaymentLimitQueries.GetDailyTotalAsync(_db, payment.CustomerId, DateTime.UtcNow, cancellationToken);

            var limit = new DailyLimitHandler().Handle(context with { DailyTotalSoFar = dailyTotal });
            if (!limit.Passed)
            {
                rejection = limit.Reason;
            }
            else if (available < payment.Total)
            {
                // The balance check uses the TOTAL (amount + fee), because that is what is held (D-14).
                rejection = $"Insufficient funds. The total to pay is {payment.Total:0.00} EGP.";
            }
        }

        if (rejection is not null)
        {
            _db.Add(payment.TransitionTo(PaymentState.Rejected, rejection));
            await _db.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);
            return rejection;
        }

        PaymentLedger.Add(_db, payment.AgentId ?? payment.CustomerId, walletId!.Value, payment.Id, LedgerEntryType.Hold,
            -payment.Total, payment.Total, "Funds held before calling the biller.");
        _db.Add(payment.TransitionTo(PaymentState.FundsHeld, "Checks passed and funds held."));

        await _db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
        return null;
    }

    // Same key again: a different request is a 409, the same request gets the current state (US-17).
    private async Task<PayResult> RepeatAsync(IdempotencyRecord record, string hash, CancellationToken cancellationToken)
    {
        if (record.RequestHash != hash)
        {
            return PayResult.Fail(PayResultKind.Conflict, "This Idempotency-Key was already used with a different request.");
        }

        var payment = await _db.Set<Payment>().AsNoTracking().FirstAsync(p => p.Id == record.PaymentId, cancellationToken);
        var reason = await LatestReasonAsync(payment.Id, cancellationToken);
        return new PayResult(PayResultKind.Repeated, payment, reason);
    }

    public Task<string?> LatestReasonAsync(Guid paymentId, CancellationToken cancellationToken) =>
        _db.Set<PaymentStateChange>().AsNoTracking()
            .Where(c => c.PaymentId == paymentId)
            .OrderByDescending(c => c.At)
            .Select(c => c.Reason)
            .FirstOrDefaultAsync(cancellationToken);

    // Fingerprint of WHAT was asked, so the same key with another amount or biller is caught (D-15).
    private static string ComputeHash(PayCommand cmd)
    {
        var inputs = string.Join(",", (cmd.InputValues ?? new()).OrderBy(i => i.Key).Select(i => $"{i.Key}={i.Value}"));
        var amount = cmd.Amount?.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        var raw = $"{cmd.InquiryId}|{cmd.ServiceId}|{amount}|{cmd.CustomerPhone?.Trim()}|{inputs}";
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
    }
}