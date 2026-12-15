using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PayLink.Api.Modules.Payments.Domain;
using PayLink.Api.Modules.Reconciliation.Domain;

namespace PayLink.Api.Modules.Reconciliation.Persistence;

public class ReconciliationItemConfiguration : IEntityTypeConfiguration<ReconciliationItem>
{
    public void Configure(EntityTypeBuilder<ReconciliationItem> builder)
    {
        builder.ToTable("reconciliation_items");
        builder.HasKey(i => i.Id);
        builder.Property(i => i.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(i => i.ReportId).HasColumnName("report_id").IsRequired();
        builder.Property(i => i.PaymentId).HasColumnName("payment_id");
        builder.Property(i => i.Reference).HasColumnName("reference").HasMaxLength(100).IsRequired();
        builder.Property(i => i.Result).HasColumnName("result").HasConversion<string>().HasMaxLength(30).IsRequired();
        builder.Property(i => i.PaylinkAmount).HasColumnName("paylink_amount").HasPrecision(18, 2);
        builder.Property(i => i.FileAmount).HasColumnName("file_amount").HasPrecision(18, 2);
        builder.Property(i => i.PaylinkState).HasColumnName("paylink_state").HasConversion<string>().HasMaxLength(20);
        builder.Property(i => i.Reviewed).HasColumnName("reviewed").IsRequired();

        builder.HasOne<ReconciliationReport>().WithMany().HasForeignKey(i => i.ReportId);
        builder.HasOne<Payment>().WithMany().HasForeignKey(i => i.PaymentId);
    }
}