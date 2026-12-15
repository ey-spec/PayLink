using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PayLink.Api.Modules.Catalog.Domain;
using PayLink.Api.Modules.Fees.Domain;

namespace PayLink.Api.Modules.Fees.Persistence;

public class PromotionConfiguration : IEntityTypeConfiguration<Promotion>
{
    public void Configure(EntityTypeBuilder<Promotion> builder)
    {
        builder.ToTable("promotions");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(p => p.BillerId).HasColumnName("biller_id").IsRequired();
        builder.Property(p => p.StartDate).HasColumnName("start_date").IsRequired();
        builder.Property(p => p.EndDate).HasColumnName("end_date").IsRequired();

        builder.HasOne<Biller>().WithMany().HasForeignKey(p => p.BillerId);
    }
}