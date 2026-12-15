using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PayLink.Api.Modules.Accounts.Domain;
using PayLink.Api.Modules.Fraud.Domain;

namespace PayLink.Api.Modules.Fraud.Persistence;

public class AccountBlockConfiguration : IEntityTypeConfiguration<AccountBlock>
{
    public void Configure(EntityTypeBuilder<AccountBlock> builder)
    {
        builder.ToTable("account_blocks");
        builder.HasKey(b => b.Id);
        builder.Property(b => b.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(b => b.AccountId).HasColumnName("account_id").IsRequired();
        builder.Property(b => b.BlockedBy).HasColumnName("blocked_by").IsRequired();
        builder.Property(b => b.LiftedBy).HasColumnName("lifted_by");
        builder.Property(b => b.Type).HasColumnName("type").HasConversion<string>().HasMaxLength(30).IsRequired();
        builder.Property(b => b.Reason).HasColumnName("reason").HasMaxLength(500).IsRequired();
        builder.Property(b => b.BlockedAt).HasColumnName("blocked_at").IsRequired();
        builder.Property(b => b.Until).HasColumnName("until");
        builder.Property(b => b.LiftedAt).HasColumnName("lifted_at");

        builder.HasIndex(b => b.AccountId); // "is this account blocked?" runs on every payment

        builder.HasOne<Account>().WithMany().HasForeignKey(b => b.AccountId);
        builder.HasOne<Account>().WithMany().HasForeignKey(b => b.BlockedBy);
        builder.HasOne<Account>().WithMany().HasForeignKey(b => b.LiftedBy);
    }
}