using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PayLink.Api.Modules.Accounts.Domain;
using PayLink.Api.Modules.Fees.Domain;
using PayLink.Api.Modules.Payments.Domain;

namespace PayLink.Api.Modules.Fees.Persistence;

public class CommissionConfiguration : IEntityTypeConfiguration<Commission>
{
    public void Configure(EntityTypeBuilder<Commission> builder)
    {
        builder.ToTable("commissions");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(c => c.PaymentId).HasColumnName("payment_id").IsRequired();
        builder.Property(c => c.AgentId).HasColumnName("agent_id").IsRequired();
        builder.Property(c => c.Amount).HasColumnName("amount").HasPrecision(18, 2).IsRequired();
        builder.Property(c => c.CreditedAt).HasColumnName("credited_at").IsRequired();

        // D-9: one commission per payment. The 1-to-1 relation creates the unique index.
        builder.HasOne<Payment>().WithOne().HasForeignKey<Commission>(c => c.PaymentId);
        builder.HasOne<Account>().WithMany().HasForeignKey(c => c.AgentId);
    }
}