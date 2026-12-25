using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Portal.Contracts.Notifications;

namespace Portal.Api.Notifications;

[ApiController]
[Authorize]
[Route("api/notifications")]
[ResponseCache(NoStore = true)]
public sealed class NotificationsController(INotificationRepository repository) : ControllerBase
{
    private bool TryGetUserId(out Guid id) =>
        Guid.TryParse(User.FindFirstValue("sub") ?? User.FindFirstValue(ClaimTypes.NameIdentifier), out id);

    [HttpGet("preferences")]
    public async Task<ActionResult<NotificationPreferences>> GetPreferences(CancellationToken token)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        return await repository.GetPreferencesAsync(userId, token);
    }

    [HttpPut("preferences")]
    public async Task<IActionResult> SavePreferences(NotificationPreferences preferences, CancellationToken token)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        if (preferences.TimingError() is { } error)
        {
            ModelState.AddModelError(nameof(preferences.FirstReminderMinutes), error);
            return ValidationProblem(ModelState);
        }
        await repository.SavePreferencesAsync(userId, preferences, token);
        return NoContent();
    }

    [HttpGet]
    public async Task<ActionResult<List<NotificationResponse>>> List([FromQuery] PageQuery page, bool unreadOnly, CancellationToken token)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        return await repository.ListAsync(userId, page, unreadOnly, token);
    }

    [HttpGet("unread-count")]
    public async Task<ActionResult<long>> UnreadCount(CancellationToken token)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        return await repository.CountAsync(userId, token);
    }

    [HttpPut("{id:guid}/read")]
    public async Task<IActionResult> Read(Guid id, CancellationToken token)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        return await repository.ReadAsync(userId, id, token) ? NoContent() : NotFound();
    }

    [HttpPut("read-all")]
    public async Task<IActionResult> ReadAll(CancellationToken token)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        await repository.ReadAsync(userId, null, token);
        return NoContent();
    }
}
