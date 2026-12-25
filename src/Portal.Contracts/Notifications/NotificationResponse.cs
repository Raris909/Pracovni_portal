namespace Portal.Contracts.Notifications;

public sealed record NotificationResponse(
    Guid Id, string Title, string Context, DateTimeOffset CreatedAt, bool IsRead,
    Guid? CompanyId, Guid? ApplicationId, Guid? ConversationId, int? ChatMessageCount = null);
