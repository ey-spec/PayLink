using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PayLink.Api.Modules.Accounts.Domain;
using PayLink.Api.Modules.Catalog.Domain;
using PayLink.Api.Modules.Payments.Domain;

namespace PayLink.Api.Modules.Payments.Persistence;

public class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> builder)
    {
        builder.ToTable("payments");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).HasColumnName("id").ValueGeneratedNever();

        builder.Property(p => p.Reference).HasColumnName("reference").IsRequired();
        builder.HasIndex(p => p.Reference).IsUnique(); // D-3

        builder.Property(p => p.CustomerId).HasColumnName("customer_id").IsRequired();
        builder.Property(p => p.AgentId).HasColumnName("agent_id");
        builder.Property(p => p.BillerServiceId).HasColumnName("biller_service_id").IsRequired();
        builder.Property(p => p.InquiryId).HasColumnName("inquiry_id");

        builder.Property(p => p.Amount).HasColumnName("amount").HasPrecision(18, 2).IsRequired();
        builder.Property(p => p.Fee).HasColumnName("fee").HasPrecision(18, 2).IsRequired();
        builder.Property(p => p.Total).HasColumnName("total").HasPrecision(18, 2).IsRequired();
        builder.Property(p => p.State).HasColumnName("state").HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(p => p.CreatedAt).HasColumnName("created_at").IsRequired();

        // Serves the daily-limit query (D-12, D-13) and NFR-2.
        builder.HasIndex(p => new { p.CustomerId, p.CreatedAt });

        builder.HasOne<Account>().WithMany().HasForeignKey(p => p.CustomerId);
        builder.HasOne<Account>().WithMany().HasForeignKey(p => p.AgentId);
        builder.HasOne<BillerService>().WithMany().HasForeignKey(p => p.BillerServiceId);
        builder.HasOne<BillInquiry>().WithOne().HasForeignKey<Payment>(p => p.InquiryId);

        // ledger_entries.payment_id -> payments.id is declared HERE, so the
        // Accounts module does not need to know about Payments.
        builder.HasMany<LedgerEntry>().WithOne().HasForeignKey(e => e.PaymentId);
    }
}