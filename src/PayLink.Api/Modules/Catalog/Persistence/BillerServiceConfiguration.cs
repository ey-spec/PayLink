using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PayLink.Api.Modules.Catalog.Domain;

namespace PayLink.Api.Modules.Catalog.Persistence;

public class BillerServiceConfiguration : IEntityTypeConfiguration<BillerService>
{
    public void Configure(EntityTypeBuilder<BillerService> builder)
    {
        builder.ToTable("biller_services");
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(s => s.BillerId).HasColumnName("biller_id").IsRequired();
        builder.Property(s => s.Name).HasColumnName("name").HasMaxLength(100).IsRequired();
        builder.Property(s => s.MinAmount).HasColumnName("min_amount").HasPrecision(18, 2).IsRequired();
        builder.Property(s => s.MaxAmount).HasColumnName("max_amount").HasPrecision(18, 2).IsRequired();
        builder.Property(s => s.Active).HasColumnName("active").IsRequired();

        builder.HasOne<Biller>().WithMany().HasForeignKey(s => s.BillerId);
    }
}