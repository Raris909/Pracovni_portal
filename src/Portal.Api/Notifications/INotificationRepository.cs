using Portal.Contracts.Notifications;

namespace Portal.Api.Notifications;

public interface INotificationRepository
{
    Task<NotificationPreferences> GetPreferencesAsync(Guid userId, CancellationToken token);
    Task SavePreferencesAsync(Guid userId, NotificationPreferences preferences, CancellationToken token);
    Task<int> ProcessReminderBatchAsync(DateTimeOffset now, CancellationToken token);
    Task<List<NotificationResponse>> ListAsync(Guid userId, PageQuery page, bool unreadOnly, CancellationToken token);
    Task<long> CountAsync(Guid userId, CancellationToken token);
    Task<bool> ReadAsync(Guid userId, Guid? id, CancellationToken token);
}
