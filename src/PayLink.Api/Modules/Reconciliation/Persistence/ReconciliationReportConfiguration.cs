using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PayLink.Api.Modules.Reconciliation.Domain;

namespace PayLink.Api.Modules.Reconciliation.Persistence;

public class ReconciliationReportConfiguration : IEntityTypeConfiguration<ReconciliationReport>
{
    public void Configure(EntityTypeBuilder<ReconciliationReport> builder)
    {
        builder.ToTable("reconciliation_reports");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(r => r.FileId).HasColumnName("file_id").IsRequired();
        builder.Property(r => r.BusinessDate).HasColumnName("business_date").IsRequired();
        builder.Property(r => r.CreatedAt).HasColumnName("created_at").IsRequired();

        builder.HasOne<SettlementFile>().WithMany().HasForeignKey(r => r.FileId);
    }
}