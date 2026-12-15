using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PayLink.Api.Modules.Catalog.Domain;
using PayLink.Api.Modules.Reconciliation.Domain;

namespace PayLink.Api.Modules.Reconciliation.Persistence;

public class SettlementFileConfiguration : IEntityTypeConfiguration<SettlementFile>
{
    public void Configure(EntityTypeBuilder<SettlementFile> builder)
    {
        builder.ToTable("settlement_files");
        builder.HasKey(f => f.Id);
        builder.Property(f => f.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(f => f.BillerId).HasColumnName("biller_id").IsRequired();
        builder.Property(f => f.BusinessDate).HasColumnName("business_date").IsRequired();
        builder.Property(f => f.PeriodFrom).HasColumnName("period_from").IsRequired();
        builder.Property(f => f.PeriodTo).HasColumnName("period_to").IsRequired();
        builder.Property(f => f.FileHash).HasColumnName("file_hash").HasMaxLength(64).IsRequired();
        builder.HasIndex(f => f.FileHash).IsUnique(); // the same file is never processed twice (US-33)
        builder.Property(f => f.Status).HasColumnName("status").HasMaxLength(30).IsRequired();

        builder.HasOne<Biller>().WithMany().HasForeignKey(f => f.BillerId);
    }
}