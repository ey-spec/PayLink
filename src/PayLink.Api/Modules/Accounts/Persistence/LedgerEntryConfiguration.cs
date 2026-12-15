using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PayLink.Api.Modules.Accounts.Domain;

namespace PayLink.Api.Modules.Accounts.Persistence;

public class LedgerEntryConfiguration : IEntityTypeConfiguration<LedgerEntry>
{
    public void Configure(EntityTypeBuilder<LedgerEntry> builder)
    {
        builder.ToTable("ledger_entries");

        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasColumnName("id").ValueGeneratedNever();

        builder.Property(e => e.WalletId).HasColumnName("wallet_id").IsRequired();
        builder.HasOne<Wallet>()
            .WithMany()
            .HasForeignKey(e => e.WalletId)
            .OnDelete(DeleteBehavior.Restrict);

        // The FK to payments is added when the Payments module exists.
        builder.Property(e => e.PaymentId).HasColumnName("payment_id");

        builder.Property(e => e.Type).HasColumnName("type").HasConversion<string>().HasMaxLength(20).IsRequired();

        // Exact decimals, never float (NFR-7).
        builder.Property(e => e.AvailableDelta).HasColumnName("available_delta").HasPrecision(18, 2).IsRequired();
        builder.Property(e => e.HeldDelta).HasColumnName("held_delta").HasPrecision(18, 2).IsRequired();

        builder.Property(e => e.CreatedAt).HasColumnName("created_at").IsRequired();
    }
}