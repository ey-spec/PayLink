using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PayLink.Api.Modules.Accounts.Domain;
using PayLink.Api.Modules.Payments.Domain;

namespace PayLink.Api.Modules.Payments.Persistence;

public class IdempotencyRecordConfiguration : IEntityTypeConfiguration<IdempotencyRecord>
{
    public void Configure(EntityTypeBuilder<IdempotencyRecord> builder)
    {
        builder.ToTable("idempotency_records");
        builder.HasKey(i => i.Id);
        builder.Property(i => i.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(i => i.AccountId).HasColumnName("account_id").IsRequired();
        builder.Property(i => i.Key).HasColumnName("key").HasMaxLength(100).IsRequired();
        builder.Property(i => i.RequestHash).HasColumnName("request_hash").HasMaxLength(64).IsRequired();
        builder.Property(i => i.PaymentId).HasColumnName("payment_id").IsRequired();
        builder.Property(i => i.StoredResponse).HasColumnName("stored_response").HasColumnType("jsonb");

        // D-15: a key belongs to one account. This is what stops a double charge (§2.7 case 1).
        builder.HasIndex(i => new { i.AccountId, i.Key }).IsUnique();

        builder.HasOne<Account>().WithMany().HasForeignKey(i => i.AccountId);
        builder.HasOne<Payment>().WithOne().HasForeignKey<IdempotencyRecord>(i => i.PaymentId);
    }
}