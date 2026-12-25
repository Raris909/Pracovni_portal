using Microsoft.AspNetCore.SignalR;
using Npgsql;

namespace Portal.Api.Notifications;

public sealed class NotificationListener(
    NpgsqlDataSource database,
    IHubContext<NotificationHub> hub,
    ILogger<NotificationListener> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ListenAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Notification listener disconnected. Retrying in 5 seconds.");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    private async Task ListenAsync(CancellationToken token)
    {
        await using var connection = await database.OpenConnectionAsync(token);
        var recipients = new HashSet<string>();
        connection.Notification += (_, args) =>
        {
            if (Guid.TryParse(args.Payload, out var userId))
                recipients.Add(userId.ToString());
        };
        await using var listen = new NpgsqlCommand("LISTEN portal_notification_changes", connection);
        await listen.ExecuteNonQueryAsync(token);
        // LISTEN has no replay. Clients connected during a database outage need a fresh snapshot.
        await hub.Clients.All.SendAsync("NotificationsChanged", token);
        while (!token.IsCancellationRequested)
        {
            if (!await connection.WaitAsync(TimeSpan.FromSeconds(30), token))
            {
                await using var ping = new NpgsqlCommand("SELECT 1", connection);
                await ping.ExecuteNonQueryAsync(token);
            }
            if (recipients.Count == 0) continue;
            await hub.Clients.Groups(recipients.ToArray()).SendAsync("NotificationsChanged", token);
            recipients.Clear();
        }
    }
}
