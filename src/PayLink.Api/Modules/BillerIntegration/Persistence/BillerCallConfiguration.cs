using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PayLink.Api.Modules.BillerIntegration.Domain;
using PayLink.Api.Modules.Catalog.Domain;
using PayLink.Api.Modules.Payments.Domain;

namespace PayLink.Api.Modules.BillerIntegration.Persistence;

public class BillerCallConfiguration : IEntityTypeConfiguration<BillerCall>
{
    public void Configure(EntityTypeBuilder<BillerCall> builder)
    {
        builder.ToTable("biller_calls");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(c => c.PaymentId).HasColumnName("payment_id").IsRequired();
        builder.Property(c => c.BillerId).HasColumnName("biller_id").IsRequired();
        builder.Property(c => c.AttemptNo).HasColumnName("attempt_no").IsRequired();
        builder.Property(c => c.BillerReference).HasColumnName("biller_reference").HasMaxLength(100);
        builder.Property(c => c.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(c => c.RawRequest).HasColumnName("raw_request").HasColumnType("text").IsRequired();
        builder.Property(c => c.RawResponse).HasColumnName("raw_response").HasColumnType("text");
        builder.Property(c => c.At).HasColumnName("at").IsRequired();

        builder.HasIndex(c => new { c.PaymentId, c.AttemptNo }).IsUnique();

        builder.HasOne<Payment>().WithMany().HasForeignKey(c => c.PaymentId);
        builder.HasOne<Biller>().WithMany().HasForeignKey(c => c.BillerId);
    }
}