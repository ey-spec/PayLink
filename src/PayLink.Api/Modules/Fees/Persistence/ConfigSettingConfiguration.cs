using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PayLink.Api.Modules.Fees.Domain;

namespace PayLink.Api.Modules.Fees.Persistence;

public class ConfigSettingConfiguration : IEntityTypeConfiguration<ConfigSetting>
{
    public void Configure(EntityTypeBuilder<ConfigSetting> builder)
    {
        builder.ToTable("config_settings");
        builder.HasKey(s => s.Key);
        builder.Property(s => s.Key).HasColumnName("key").HasMaxLength(100).ValueGeneratedNever();
        builder.Property(s => s.Value).HasColumnName("value").HasMaxLength(500).IsRequired();
        builder.Property(s => s.UpdatedAt).HasColumnName("updated_at").IsRequired();
    }
}