using Npgsql;
using Portal.Contracts.Notifications;

namespace Portal.Api.Notifications;

public sealed class NotificationRepository(NpgsqlDataSource database) : INotificationRepository
{
    public async Task<NotificationPreferences> GetPreferencesAsync(Guid userId, CancellationToken token)
    {
        await using var command = database.CreateCommand("""
            SELECT chat, applications, interviews, team, first_reminder_since IS NOT NULL, second_reminder_since IS NOT NULL,
                   first_reminder_minutes, second_reminder_minutes
            FROM portal.notification_preferences WHERE user_id = $1
            """);
        command.Parameters.AddWithValue(userId);
        await using var reader = await command.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token)) return new();
        return new(reader.GetBoolean(0), reader.GetBoolean(1), reader.GetBoolean(2),
            reader.GetBoolean(3), reader.GetBoolean(4), reader.GetBoolean(5), reader.GetInt32(6), reader.GetInt32(7));
    }

    public async Task SavePreferencesAsync(Guid userId, NotificationPreferences preferences, CancellationToken token)
    {
        await using var command = database.CreateCommand("""
            INSERT INTO portal.notification_preferences AS p
                (user_id, chat, applications, interviews, team, first_reminder_minutes, second_reminder_minutes,
                 first_reminder_since, second_reminder_since)
            VALUES ($1, $2, $3, $4, $5, $8, $9,
                    CASE WHEN NOT $6 THEN NULL WHEN $8 = 1440 THEN '-infinity'::timestamptz ELSE now() END,
                    CASE WHEN NOT $7 THEN NULL WHEN $9 = 60 THEN '-infinity'::timestamptz ELSE now() END)
            ON CONFLICT (user_id) DO UPDATE SET
                chat = EXCLUDED.chat, applications = EXCLUDED.applications,
                interviews = EXCLUDED.interviews, team = EXCLUDED.team,
                first_reminder_minutes = $8, second_reminder_minutes = $9,
                first_reminder_since = CASE WHEN NOT $6 THEN NULL WHEN p.first_reminder_minutes <> $8 THEN now()
                    ELSE COALESCE(p.first_reminder_since, now()) END,
                second_reminder_since = CASE WHEN NOT $7 THEN NULL WHEN p.second_reminder_minutes <> $9 THEN now()
                    ELSE COALESCE(p.second_reminder_since, now()) END
            """);
        command.Parameters.AddWithValue(userId);
        command.Parameters.AddWithValue(preferences.Chat);
        command.Parameters.AddWithValue(preferences.Applications);
        command.Parameters.AddWithValue(preferences.Interviews);
        command.Parameters.AddWithValue(preferences.Team);
        command.Parameters.AddWithValue(preferences.Reminder24Hours);
        command.Parameters.AddWithValue(preferences.Reminder1Hour);
        command.Parameters.AddWithValue(preferences.FirstReminderMinutes);
        command.Parameters.AddWithValue(preferences.SecondReminderMinutes);
        await command.ExecuteNonQueryAsync(token);
    }

    public async Task<int> ProcessReminderBatchAsync(DateTimeOffset now, CancellationToken token)
    {
        await using var command = database.CreateCommand("SELECT portal.dispatch_interview_reminders($1)");
        command.Parameters.AddWithValue(now.ToUniversalTime());
        return (int)(await command.ExecuteScalarAsync(token))!;
    }

    public async Task<List<NotificationResponse>> ListAsync(Guid userId, PageQuery page, bool unreadOnly, CancellationToken token)
    {
        await using var command = database.CreateCommand("""
            SELECT id, title, context, created_at, is_read, company_id, application_id, conversation_id, chat_message_count
            FROM portal.visible_notifications WHERE user_id = @UserId
              AND (NOT @UnreadOnly OR NOT is_read)
            ORDER BY created_at DESC, id DESC LIMIT @Limit OFFSET @Offset
            """);
        command.Parameters.AddWithValue("UserId", userId);
        command.Parameters.AddWithValue("UnreadOnly", unreadOnly);
        page.AddParameters(command);
        await using var reader = await command.ExecuteReaderAsync(token);
        var items = new List<NotificationResponse>();
        while (await reader.ReadAsync(token))
        {
            int? messages = reader.IsDBNull(8) ? null : reader.GetInt32(8);
            var title = messages switch
            {
                >= 5 => reader.GetBoolean(4) ? $"{messages} zpráv v chatu" : $"{messages} nových zpráv v chatu",
                >= 2 => reader.GetBoolean(4) ? $"{messages} zprávy v chatu" : $"{messages} nové zprávy v chatu",
                1 when reader.GetBoolean(4) => "Zpráva v chatu",
                _ => reader.GetString(1)
            };
            items.Add(new(reader.GetGuid(0), title, reader.GetString(2),
                reader.GetFieldValue<DateTimeOffset>(3), reader.GetBoolean(4),
                reader.IsDBNull(5) ? null : reader.GetGuid(5),
                reader.IsDBNull(6) ? null : reader.GetGuid(6),
                reader.IsDBNull(7) ? null : reader.GetGuid(7), messages));
        }
        return items;
    }

    public async Task<long> CountAsync(Guid userId, CancellationToken token)
    {
        await using var command = database.CreateCommand("""
            SELECT count(*) FROM portal.visible_notifications WHERE user_id = $1 AND NOT is_read
            """);
        command.Parameters.AddWithValue(userId);
        return (long)(await command.ExecuteScalarAsync(token))!;
    }

    public async Task<bool> ReadAsync(Guid userId, Guid? id, CancellationToken token)
    {
        var filter = id.HasValue ? "id = $2" : "NOT is_read";
        await using var command = database.CreateCommand(
            $"UPDATE portal.visible_notifications SET is_read = true WHERE user_id = $1 AND {filter}");
        command.Parameters.AddWithValue(userId);
        if (id.HasValue)
            command.Parameters.AddWithValue(id.Value);
        return await command.ExecuteNonQueryAsync(token) > 0;
    }
}
