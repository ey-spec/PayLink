// Logical purpose: Returns PayLink's own SYSTEM account and wallet, creating them the first time they are needed.
// Business purpose: Fee income needs a wallet to land in, and the velocity block needs a "who blocked" account
//                   (ERD open point "PayLink system wallet"). It has no password, so nobody can log in as it.
//                   Call it BEFORE you change other entities: a lost creation race detaches only the two new rows.

using Microsoft.EntityFrameworkCore;
using PayLink.Api.Infrastructure.Persistence;
using PayLink.Api.Modules.Accounts.Domain;

namespace PayLink.Api.Modules.Accounts.Application;

public sealed class SystemAccountProvider
{
    public const string SystemPhone = "PAYLINK-SYSTEM";

    private readonly PayLinkDbContext _db;

    public SystemAccountProvider(PayLinkDbContext db) => _db = db;

    public async Task<(Account Account, Wallet Wallet)> GetAsync(CancellationToken cancellationToken)
    {
        var account = await _db.Set<Account>().FirstOrDefaultAsync(a => a.Phone == SystemPhone, cancellationToken);
        if (account is null)
        {
            var created = new Account(SystemPhone, "PayLink System", AccountRole.System);
            var createdWallet = new Wallet(created.Id);
            _db.Add(created);
            _db.Add(createdWallet);
            try
            {
                await _db.SaveChangesAsync(cancellationToken);
                return (created, createdWallet);
            }
            catch (DbUpdateException)
            {
                // Another request created it first (unique phone). Drop ours and read theirs.
                _db.Entry(created).State = EntityState.Detached;
                _db.Entry(createdWallet).State = EntityState.Detached;
                account = await _db.Set<Account>().FirstAsync(a => a.Phone == SystemPhone, cancellationToken);
            }
        }

        var wallet = await _db.Set<Wallet>().FirstAsync(w => w.AccountId == account.Id, cancellationToken);
        return (account, wallet);
    }
}