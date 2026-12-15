using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PayLink.Api.Modules.Accounts.Domain;
using PayLink.Api.Modules.Notifications.Domain;
using PayLink.Api.Modules.Payments.Domain;

namespace PayLink.Api.Modules.Notifications.Persistence;

public class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> builder)
    {
        builder.ToTable("notifications");
        builder.HasKey(n => n.Id);
        builder.Property(n => n.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(n => n.TemplateId).HasColumnName("template_id").IsRequired();
        builder.Property(n => n.RecipientId).HasColumnName("recipient_id").IsRequired();
        builder.Property(n => n.PaymentId).HasColumnName("payment_id").IsRequired();
        builder.Property(n => n.Channel).HasColumnName("channel").HasConversion<string>().HasMaxLength(10).IsRequired();
        builder.Property(n => n.Body).HasColumnName("body").HasMaxLength(1000).IsRequired();
        builder.Property(n => n.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20).IsRequired();

        builder.HasOne<NotificationTemplate>().WithMany().HasForeignKey(n => n.TemplateId);
        builder.HasOne<Account>().WithMany().HasForeignKey(n => n.RecipientId);
        builder.HasOne<Payment>().WithMany().HasForeignKey(n => n.PaymentId);
    }
}