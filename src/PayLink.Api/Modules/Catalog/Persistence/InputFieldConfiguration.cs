using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PayLink.Api.Modules.Catalog.Domain;

namespace PayLink.Api.Modules.Catalog.Persistence;

public class InputFieldConfiguration : IEntityTypeConfiguration<InputField>
{
    public void Configure(EntityTypeBuilder<InputField> builder)
    {
        builder.ToTable("input_fields");
        builder.HasKey(f => f.Id);
        builder.Property(f => f.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(f => f.BillerServiceId).HasColumnName("biller_service_id").IsRequired();
        builder.Property(f => f.Name).HasColumnName("name").HasMaxLength(50).IsRequired();
        builder.Property(f => f.Label).HasColumnName("label").HasMaxLength(100).IsRequired();
        builder.Property(f => f.ValidationPattern).HasColumnName("validation_pattern").HasMaxLength(200).IsRequired();

        builder.HasOne<BillerService>().WithMany().HasForeignKey(f => f.BillerServiceId);
    }
}