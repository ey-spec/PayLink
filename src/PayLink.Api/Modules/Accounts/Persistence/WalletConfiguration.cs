using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PayLink.Api.Modules.Accounts.Domain;

namespace PayLink.Api.Modules.Accounts.Persistence;

public class WalletConfiguration : IEntityTypeConfiguration<Wallet>
{
    public void Configure(EntityTypeBuilder<Wallet> builder)
    {
        builder.ToTable("wallets");

        builder.HasKey(w => w.Id);
        builder.Property(w => w.Id).HasColumnName("id").ValueGeneratedNever();

        builder.Property(w => w.AccountId).HasColumnName("account_id").IsRequired();

        // One wallet per account: a real FK plus a unique index.
        builder.HasOne<Account>()
            .WithOne()
            .HasForeignKey<Wallet>(w => w.AccountId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}