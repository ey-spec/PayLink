// Logical purpose: EF Core + PostgreSQL backing store for Notifications, NotificationTemplates, and NotificationAttempts.
// Business purpose: Loads recipient phone & biller name for templates, auto-creates missing default templates
//                   safely, and persists every delivery attempt for Support inspection (US-31, US-32, US-35).

using Microsoft.EntityFrameworkCore;
using Npgsql;
using PayLink.Api.Infrastructure.Persistence;
using PayLink.Api.Modules.Accounts.Domain;
using PayLink.Api.Modules.Catalog.Domain;
using PayLink.Api.Modules.Notifications.Domain;
using PayLink.Api.Modules.Payments.Domain;

namespace PayLink.Api.Modules.Notifications.Application;

public sealed class EfNotificationStore : INotificationStore
{
    private readonly PayLinkDbContext _db;

    public EfNotificationStore(PayLinkDbContext db) => _db = db;

    public async Task<NotificationDeliveryContext?> LoadContextAsync(
        Guid paymentId,
        Guid recipientId,
        CancellationToken cancellationToken)
    {
        var phone = await _db.Set<Account>()
            .AsNoTracking()
            .Where(a => a.Id == recipientId)
            .Select(a => a.Phone)
            .FirstOrDefaultAsync(cancellationToken);

        if (phone is null)
        {
            return null;
        }

        var billerName = await (
            from p in _db.Set<Payment>().AsNoTracking()
            join s in _db.Set<BillerService>().AsNoTracking() on p.BillerServiceId equals s.Id
            join b in _db.Set<Biller>().AsNoTracking() on s.BillerId equals b.Id
            where p.Id == paymentId
            select b.Name
        ).FirstOrDefaultAsync(cancellationToken);

        return new NotificationDeliveryContext(phone, billerName ?? "Biller");
    }

    public async Task<NotificationTemplate> GetOrCreateTemplateAsync(
        string code,
        Channel channel,
        string defaultText,
        CancellationToken cancellationToken)
    {
        var existing = await _db.Set<NotificationTemplate>()
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Code == code && t.Channel == channel, cancellationToken);

        if (existing is not null)
        {
            return existing;
        }

        var created = new NotificationTemplate(code, channel, defaultText);
        _db.Add(created);
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
            return created;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Another concurrent event created this template first; drop ours and read theirs.
            _db.Entry(created).State = EntityState.Detached;
            return await _db.Set<NotificationTemplate>()
                .AsNoTracking()
                .FirstAsync(t => t.Code == code && t.Channel == channel, cancellationToken);
        }
    }

    public async Task CreateNotificationAsync(Notification notification, CancellationToken cancellationToken)
    {
        _db.Add(notification);
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task RecordAttemptAndStatusAsync(
        Notification notification,
        NotificationAttempt attempt,
        CancellationToken cancellationToken)
    {
        _db.Add(attempt);
        await _db.SaveChangesAsync(cancellationToken);
    }
}
