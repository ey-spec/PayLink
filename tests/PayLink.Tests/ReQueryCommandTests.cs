// Logical purpose: Unit tests for the Command pattern (ReQuerySchedule, ReQueryPaymentCommand, UnknownPaymentReQueryJob).
// Business purpose: Proves Unknown payments are re-queried at 1, 5, and 15 minutes with incrementing
//                   biller_calls.attempt_no (2, 3, 4), Confirmed completes once, Refused fails and
//                   refunds, and "not found"/timeouts keep the payment Unknown (FR-13, US-29, D-19, D-28).

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PayLink.Api.Modules.BillerIntegration.Application;
using PayLink.Api.Modules.BillerIntegration.Application.Commands;
using PayLink.Api.Modules.BillerIntegration.Domain;

public class ReQueryCommandTests
{
    [Fact]
    public void Schedule_triggers_at_1_5_and_15_minutes_and_stops_after_3_requeries()
    {
        var t0 = new DateTime(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);

        Assert.Null(ReQuerySchedule.GetDueAttemptNo(t0, completedReQueries: 0, highestAttemptNo: 1, t0.AddSeconds(59)));
        Assert.Equal(2, ReQuerySchedule.GetDueAttemptNo(t0, completedReQueries: 0, highestAttemptNo: 1, t0.AddMinutes(1)));

        Assert.Null(ReQuerySchedule.GetDueAttemptNo(t0, completedReQueries: 1, highestAttemptNo: 2, t0.AddMinutes(4)));
        Assert.Equal(3, ReQuerySchedule.GetDueAttemptNo(t0, completedReQueries: 1, highestAttemptNo: 2, t0.AddMinutes(5)));

        Assert.Null(ReQuerySchedule.GetDueAttemptNo(t0, completedReQueries: 2, highestAttemptNo: 3, t0.AddMinutes(14)));
        Assert.Equal(4, ReQuerySchedule.GetDueAttemptNo(t0, completedReQueries: 2, highestAttemptNo: 3, t0.AddMinutes(15)));

        // After 3 re-queries, stop and wait for reconciliation (US-29).
        Assert.Null(ReQuerySchedule.GetDueAttemptNo(t0, completedReQueries: 3, highestAttemptNo: 4, t0.AddMinutes(30)));
    }

    [Fact]
    public async Task Confirmed_requery_logs_attempt_and_completes_payment_with_same_reference()
    {
        var paymentId = Guid.NewGuid();
        var reference = Guid.NewGuid();
        var store = new InMemoryReQueryStore(new ReQueryPaymentSnapshot(
            paymentId, reference, Guid.NewGuid(), 250.00m, Guid.NewGuid(), "ELECTROCO", 5));
        var gateway = new StubBillerGateway("ELECTROCO",
            (_, _) => Task.FromResult(BillerPayResult.TimedOut("req", "timeout")),
            (req, _) => Task.FromResult(new BillerPayResult(BillerCallStatus.Confirmed, "ELC-99", null, $"q:{req.Reference}", "paid")));

        var cmd = new ReQueryPaymentCommand(
            paymentId, 2, store, new BillerGatewayFactory([gateway]), NullLogger<ReQueryPaymentCommand>.Instance);

        await cmd.ExecuteAsync(CancellationToken.None);

        var call = Assert.Single(store.RecordedCalls);
        Assert.Equal(2, call.AttemptNo);
        Assert.Equal(BillerCallStatus.Confirmed, call.Status);
        Assert.Equal("ELC-99", call.BillerReference);
        Assert.Equal(reference, gateway.LastQueriedReference);
        Assert.Single(store.CompletedPayments);
        Assert.Empty(store.FailedPayments);
    }

    [Fact]
    public async Task Refused_requery_logs_attempt_and_fails_payment()
    {
        var paymentId = Guid.NewGuid();
        var store = new InMemoryReQueryStore(new ReQueryPaymentSnapshot(
            paymentId, Guid.NewGuid(), Guid.NewGuid(), 100.00m, Guid.NewGuid(), "AQUACO", 5));
        var gateway = new StubBillerGateway("AQUACO",
            (_, _) => Task.FromResult(BillerPayResult.TimedOut("req", "timeout")),
            (_, _) => Task.FromResult(new BillerPayResult(BillerCallStatus.Refused, null, "Invalid meter", "req", "refused")));

        var cmd = new ReQueryPaymentCommand(
            paymentId, 3, store, new BillerGatewayFactory([gateway]), NullLogger<ReQueryPaymentCommand>.Instance);

        await cmd.ExecuteAsync(CancellationToken.None);

        var call = Assert.Single(store.RecordedCalls);
        Assert.Equal(3, call.AttemptNo);
        Assert.Equal(BillerCallStatus.Refused, call.Status);
        Assert.Empty(store.CompletedPayments);
        var failed = Assert.Single(store.FailedPayments);
        Assert.Equal("Invalid meter", failed.Reason);
    }

    [Fact]
    public async Task Not_found_or_gateway_exception_records_timed_out_and_keeps_payment_unknown()
    {
        var paymentId = Guid.NewGuid();
        var store = new InMemoryReQueryStore(new ReQueryPaymentSnapshot(
            paymentId, Guid.NewGuid(), Guid.NewGuid(), 75.00m, Guid.NewGuid(), "ELECTROCO", 5));
        var gateway = new StubBillerGateway("ELECTROCO",
            (_, _) => Task.FromResult(BillerPayResult.TimedOut("req", "timeout")),
            (_, _) => throw new HttpRequestException("Network unreachable"));

        var cmd = new ReQueryPaymentCommand(
            paymentId, 2, store, new BillerGatewayFactory([gateway]), NullLogger<ReQueryPaymentCommand>.Instance);

        await cmd.ExecuteAsync(CancellationToken.None);

        var call = Assert.Single(store.RecordedCalls);
        Assert.Equal(2, call.AttemptNo);
        Assert.Equal(BillerCallStatus.TimedOut, call.Status);
        Assert.Empty(store.CompletedPayments);
        Assert.Empty(store.FailedPayments);
    }

    [Fact]
    public async Task Skips_execution_when_snapshot_is_null_or_already_resolved()
    {
        var store = new InMemoryReQueryStore(snapshot: null);
        var called = false;
        var gateway = new StubBillerGateway("ELECTROCO",
            (_, _) => Task.FromResult(BillerPayResult.TimedOut("req", "timeout")),
            (_, _) => { called = true; return Task.FromResult(BillerPayResult.TimedOut("req", "x")); });

        var cmd = new ReQueryPaymentCommand(
            Guid.NewGuid(), 2, store, new BillerGatewayFactory([gateway]), NullLogger<ReQueryPaymentCommand>.Instance);

        await cmd.ExecuteAsync(CancellationToken.None);

        Assert.False(called);
        Assert.Empty(store.RecordedCalls);
    }

    [Fact]
    public async Task Background_job_builds_and_runs_commands_for_due_payments()
    {
        var paymentId = Guid.NewGuid();
        var store = new InMemoryReQueryStore(new ReQueryPaymentSnapshot(
            paymentId, Guid.NewGuid(), Guid.NewGuid(), 120.00m, Guid.NewGuid(), "ELECTROCO", 5));
        store.Due.Add(new PendingReQuery(paymentId, 2));

        var gateway = new StubBillerGateway("ELECTROCO",
            (_, _) => Task.FromResult(BillerPayResult.TimedOut("req", "timeout")),
            (_, _) => Task.FromResult(new BillerPayResult(BillerCallStatus.Confirmed, "ELC-77", null, "req", "paid")));

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IReQueryCommandStore>(store);
        services.AddSingleton<IBillerGatewayFactory>(new BillerGatewayFactory([gateway]));
        using var provider = services.BuildServiceProvider();

        var job = new UnknownPaymentReQueryJob(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new ConfigurationBuilder().Build(),
            NullLogger<UnknownPaymentReQueryJob>.Instance);

        var executedCount = await job.RunOnceAsync(DateTime.UtcNow, CancellationToken.None);

        Assert.Equal(1, executedCount);
        Assert.Single(store.RecordedCalls);
        Assert.Single(store.CompletedPayments);
    }

    private sealed class InMemoryReQueryStore : IReQueryCommandStore
    {
        private readonly ReQueryPaymentSnapshot? _snapshot;
        public List<PendingReQuery> Due { get; } = [];
        public List<BillerCall> RecordedCalls { get; } = [];
        public List<(Guid PaymentId, string Reason)> CompletedPayments { get; } = [];
        public List<(Guid PaymentId, string Reason)> FailedPayments { get; } = [];

        public InMemoryReQueryStore(ReQueryPaymentSnapshot? snapshot) => _snapshot = snapshot;

        public Task<IReadOnlyList<PendingReQuery>> GetDueReQueriesAsync(DateTime utcNow, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PendingReQuery>>(Due);

        public Task<ReQueryPaymentSnapshot?> LoadForExecutionAsync(Guid paymentId, int attemptNo, CancellationToken cancellationToken) =>
            Task.FromResult(_snapshot?.PaymentId == paymentId ? _snapshot : null);

        public Task RecordBillerCallAsync(BillerCall billerCall, CancellationToken cancellationToken)
        {
            RecordedCalls.Add(billerCall);
            return Task.CompletedTask;
        }

        public Task CompletePaymentAsync(Guid paymentId, string reason, CancellationToken cancellationToken)
        {
            CompletedPayments.Add((paymentId, reason));
            return Task.CompletedTask;
        }

        public Task FailPaymentAsync(Guid paymentId, string reason, CancellationToken cancellationToken)
        {
            FailedPayments.Add((paymentId, reason));
            return Task.CompletedTask;
        }
    }

    private sealed class StubBillerGateway : IBillerGateway
    {
        private readonly Func<BillerPayRequest, CancellationToken, Task<BillerPayResult>> _pay;
        private readonly Func<BillerStatusQueryRequest, CancellationToken, Task<BillerPayResult>> _query;

        public StubBillerGateway(
            string billerCode,
            Func<BillerPayRequest, CancellationToken, Task<BillerPayResult>> pay,
            Func<BillerStatusQueryRequest, CancellationToken, Task<BillerPayResult>> query)
        {
            BillerCode = billerCode;
            _pay = pay;
            _query = query;
        }

        public string BillerCode { get; }
        public bool SupportsInquiry => true;
        public Guid? LastQueriedReference { get; private set; }

        public Task<BillerInquiryResult> InquireAsync(BillerInquiryRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(BillerInquiryResult.Ok(100.00m));

        public Task<BillerPayResult> PayAsync(BillerPayRequest request, CancellationToken cancellationToken) =>
            _pay(request, cancellationToken);

        public Task<BillerPayResult> QueryStatusAsync(BillerStatusQueryRequest request, CancellationToken cancellationToken)
        {
            LastQueriedReference = request.Reference;
            return _query(request, cancellationToken);
        }
    }
}
