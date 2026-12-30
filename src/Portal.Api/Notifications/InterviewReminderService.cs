namespace Portal.Api.Notifications;

public sealed class InterviewReminderService(
    IServiceScopeFactory scopes,
    TimeProvider clock,
    ILogger<InterviewReminderService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15), clock);
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var inbox = scope.ServiceProvider.GetRequiredService<INotificationRepository>();
                // Each call commits a separate batch. Drain a backlog without waiting for the next tick.
                int processed;
                do
                {
                    processed = await inbox.ProcessReminderBatchAsync(clock.GetUtcNow(), stoppingToken);
                }
                while (processed > 0 && !stoppingToken.IsCancellationRequested);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Unable to generate interview reminders. Retrying on the next tick.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
