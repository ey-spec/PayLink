using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PayLink.Api.Modules.Notifications.Domain;

namespace PayLink.Api.Modules.Notifications.Persistence;

public class NotificationAttemptConfiguration : IEntityTypeConfiguration<NotificationAttempt>
{
    public void Configure(EntityTypeBuilder<NotificationAttempt> builder)
    {
        builder.ToTable("notification_attempts");
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(a => a.NotificationId).HasColumnName("notification_id").IsRequired();
        builder.Property(a => a.AttemptNo).HasColumnName("attempt_no").IsRequired();
        builder.Property(a => a.Success).HasColumnName("success").IsRequired();
        builder.Property(a => a.At).HasColumnName("at").IsRequired();

        builder.HasOne<Notification>().WithMany().HasForeignKey(a => a.NotificationId);
    }
}