using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PayLink.Api.Modules.BillerIntegration.Domain;
using PayLink.Api.Modules.Payments.Domain;

namespace PayLink.Api.Modules.BillerIntegration.Persistence;

public class BillerCallbackConfiguration : IEntityTypeConfiguration<BillerCallback>
{
    public void Configure(EntityTypeBuilder<BillerCallback> builder)
    {
        builder.ToTable("biller_callbacks");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(c => c.PaymentId).HasColumnName("payment_id");
        builder.Property(c => c.Reference).HasColumnName("reference").HasMaxLength(100).IsRequired();
        builder.Property(c => c.Payload).HasColumnName("payload").HasColumnType("text").IsRequired();
        builder.Property(c => c.Outcome).HasColumnName("outcome").HasConversion<string>().HasMaxLength(30).IsRequired();
        builder.Property(c => c.ReceivedAt).HasColumnName("received_at").IsRequired();

        builder.HasOne<Payment>().WithMany().HasForeignKey(c => c.PaymentId);
    }
}