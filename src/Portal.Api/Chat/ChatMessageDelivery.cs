using Microsoft.AspNetCore.SignalR;
using Portal.Contracts.Chat;

namespace Portal.Api.Chat;

public sealed class ChatMessageDelivery(IChatRepository repository, IHubContext<ChatHub> hub)
{
    public async Task DeliverAsync(ChatMessageResponse message, CancellationToken cancellationToken = default)
    {
        // A subscription can outlive company membership or account activation.
        var participants = await repository.GetAuthorizedParticipantIdsAsync(message.ConversationId, cancellationToken);
        var groups = participants.Select(userId => SubscriptionGroup(message.ConversationId, userId)).ToArray();
        await hub.Clients.Groups(groups).SendAsync("ReceiveMessage", message, cancellationToken);
    }

    internal static string SubscriptionGroup(Guid conversationId, Guid userId) => $"{conversationId}:{userId}";
}
