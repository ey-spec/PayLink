using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PayLink.Api.Modules.Accounts.Domain;
using PayLink.Api.Modules.Catalog.Domain;
using PayLink.Api.Modules.Payments.Domain;

namespace PayLink.Api.Modules.Payments.Persistence;

public class BillInquiryConfiguration : IEntityTypeConfiguration<BillInquiry>
{
    public void Configure(EntityTypeBuilder<BillInquiry> builder)
    {
        builder.ToTable("bill_inquiries");
        builder.HasKey(i => i.Id);
        builder.Property(i => i.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(i => i.BillerServiceId).HasColumnName("biller_service_id").IsRequired();
        builder.Property(i => i.AccountId).HasColumnName("account_id").IsRequired();
        builder.Property(i => i.InputValues).HasColumnName("input_values").HasColumnType("jsonb").IsRequired();
        builder.Property(i => i.BillAmount).HasColumnName("bill_amount").HasPrecision(18, 2).IsRequired();
        builder.Property(i => i.Fee).HasColumnName("fee").HasPrecision(18, 2).IsRequired();
        builder.Property(i => i.Total).HasColumnName("total").HasPrecision(18, 2).IsRequired();
        builder.Property(i => i.ExpiresAt).HasColumnName("expires_at").IsRequired();

        builder.HasOne<BillerService>().WithMany().HasForeignKey(i => i.BillerServiceId);
        builder.HasOne<Account>().WithMany().HasForeignKey(i => i.AccountId);
    }
}