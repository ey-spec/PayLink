using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PayLink.Api.Modules.Accounts.Domain;
using PayLink.Api.Modules.Payments.Domain;

namespace PayLink.Api.Modules.Payments.Persistence;

public class RefundRequestConfiguration : IEntityTypeConfiguration<RefundRequest>
{
    public void Configure(EntityTypeBuilder<RefundRequest> builder)
    {
        builder.ToTable("refund_requests");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(r => r.PaymentId).HasColumnName("payment_id").IsRequired();
        builder.Property(r => r.RequestedBy).HasColumnName("requested_by").IsRequired();
        builder.Property(r => r.DecidedBy).HasColumnName("decided_by");
        builder.Property(r => r.Amount).HasColumnName("amount").HasPrecision(18, 2).IsRequired();
        builder.Property(r => r.Reason).HasColumnName("reason").HasMaxLength(500).IsRequired();
        builder.Property(r => r.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(r => r.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(r => r.DecidedAt).HasColumnName("decided_at");

        builder.HasOne<Payment>().WithMany().HasForeignKey(r => r.PaymentId);
        builder.HasOne<Account>().WithMany().HasForeignKey(r => r.RequestedBy);
        builder.HasOne<Account>().WithMany().HasForeignKey(r => r.DecidedBy);
    }
}