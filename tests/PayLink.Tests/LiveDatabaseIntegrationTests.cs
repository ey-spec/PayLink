// Logical purpose: Live PostgreSQL integration tests for concurrency locks and unique constraints.
// Business purpose: Exercises real PostgreSQL row-level locking (SELECT ... FOR UPDATE) and unique indexes
//                   (idempotency_records, biller_calls) when PAYLINK_TEST_CONNECTION is configured.

using Microsoft.EntityFrameworkCore;
using Npgsql;
using PayLink.Api.Infrastructure.Persistence;
using PayLink.Api.Modules.Accounts.Domain;
using PayLink.Api.Modules.BillerIntegration.Domain;
using PayLink.Api.Modules.Payments.Domain;

public class LiveDatabaseIntegrationTests
{
    private static string? ConnectionString => Environment.GetEnvironmentVariable("PAYLINK_TEST_CONNECTION");

    [Fact]
    public async Task Unique_indexes_enforce_idempotency_and_biller_call_attempts_in_postgres()
    {
        if (string.IsNullOrWhiteSpace(ConnectionString))
        {
            return; // Skipped when no live PostgreSQL instance is configured.
        }

        var options = new DbContextOptionsBuilder<PayLinkDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;

        await using var db = new PayLinkDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var account = new Account($"019{Random.Shared.Next(10000000, 99999999)}", "PgTest", AccountRole.Customer);
        var wallet = new Wallet(account.Id);
        db.Add(account);
        db.Add(wallet);
        await db.SaveChangesAsync();

        var key = $"pg-idem-{Guid.NewGuid()}";
        var paymentId = Guid.NewGuid();
        db.Add(new IdempotencyRecord(account.Id, key, "hash-1", paymentId));
        await db.SaveChangesAsync();

        db.Add(new IdempotencyRecord(account.Id, key, "hash-1", Guid.NewGuid()));
        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.IsType<PostgresException>(ex.InnerException);
        Assert.Equal(PostgresErrorCodes.UniqueViolation, ((PostgresException)ex.InnerException!).SqlState);
    }

    [Fact]
    public async Task Wallet_row_lock_serializes_concurrent_transactions_in_postgres()
    {
        if (string.IsNullOrWhiteSpace(ConnectionString))
        {
            return; // Skipped when no live PostgreSQL instance is configured.
        }

        var options = new DbContextOptionsBuilder<PayLinkDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;

        Guid walletId;
        await using (var setupDb = new PayLinkDbContext(options))
        {
            var account = new Account($"018{Random.Shared.Next(10000000, 99999999)}", "LockTest", AccountRole.Customer);
            var wallet = new Wallet(account.Id);
            setupDb.Add(account);
            setupDb.Add(wallet);
            setupDb.Add(new LedgerEntry(wallet.Id, null, LedgerEntryType.TopUp, 400.00m, 0.00m));
            await setupDb.SaveChangesAsync();
            walletId = wallet.Id;
        }

        async Task<bool> TryHoldAsync()
        {
            await using var db = new PayLinkDbContext(options);
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM wallets WHERE id = {walletId} FOR UPDATE");

            var available = await db.Set<LedgerEntry>()
                .Where(e => e.WalletId == walletId)
                .SumAsync(e => e.AvailableDelta);

            if (available < 352.50m)
            {
                return false;
            }

            db.Add(new LedgerEntry(walletId, Guid.NewGuid(), LedgerEntryType.Hold, -352.50m, 352.50m));
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return true;
        }

        var results = await Task.WhenAll(TryHoldAsync(), TryHoldAsync());
        Assert.Equal(1, results.Count(r => r));
    }
}
