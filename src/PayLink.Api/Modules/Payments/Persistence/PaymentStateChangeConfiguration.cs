using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PayLink.Api.Modules.Payments.Domain;

namespace PayLink.Api.Modules.Payments.Persistence;

public class PaymentStateChangeConfiguration : IEntityTypeConfiguration<PaymentStateChange>
{
    public void Configure(EntityTypeBuilder<PaymentStateChange> builder)
    {
        builder.ToTable("payment_state_changes");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(c => c.PaymentId).HasColumnName("payment_id").IsRequired();
        builder.Property(c => c.FromState).HasColumnName("from_state").HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(c => c.ToState).HasColumnName("to_state").HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(c => c.Reason).HasColumnName("reason").HasMaxLength(500).IsRequired();
        builder.Property(c => c.At).HasColumnName("at").IsRequired();

        builder.HasOne<Payment>().WithMany().HasForeignKey(c => c.PaymentId);
    }
}