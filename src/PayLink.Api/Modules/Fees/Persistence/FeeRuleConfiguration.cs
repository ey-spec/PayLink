using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PayLink.Api.Modules.Catalog.Domain;
using PayLink.Api.Modules.Fees.Domain;

namespace PayLink.Api.Modules.Fees.Persistence;

public class FeeRuleConfiguration : IEntityTypeConfiguration<FeeRule>
{
    public void Configure(EntityTypeBuilder<FeeRule> builder)
    {
        builder.ToTable("fee_rules");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(r => r.BillerServiceId).HasColumnName("biller_service_id").IsRequired();
        builder.Property(r => r.Type).HasColumnName("type").HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(r => r.Params).HasColumnName("params").HasColumnType("jsonb").IsRequired();

        // One rule per service: FK plus a unique index.
        builder.HasOne<BillerService>().WithOne().HasForeignKey<FeeRule>(r => r.BillerServiceId);
    }
}