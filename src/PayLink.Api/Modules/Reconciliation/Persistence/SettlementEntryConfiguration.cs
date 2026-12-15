using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PayLink.Api.Modules.Reconciliation.Domain;

namespace PayLink.Api.Modules.Reconciliation.Persistence;

public class SettlementEntryConfiguration : IEntityTypeConfiguration<SettlementEntry>
{
    public void Configure(EntityTypeBuilder<SettlementEntry> builder)
    {
        builder.ToTable("settlement_entries");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(e => e.FileId).HasColumnName("file_id").IsRequired();
        builder.Property(e => e.Reference).HasColumnName("reference").HasMaxLength(100).IsRequired();
        builder.Property(e => e.Amount).HasColumnName("amount").HasPrecision(18, 2).IsRequired();
        builder.Property(e => e.BillerStatus).HasColumnName("biller_status").HasMaxLength(30).IsRequired();

        builder.HasOne<SettlementFile>().WithMany().HasForeignKey(e => e.FileId);
    }
}