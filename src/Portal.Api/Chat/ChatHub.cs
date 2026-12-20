using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Portal.Api.Auth;

namespace Portal.Api.Chat;

[Authorize]
public sealed class ChatHub(
    IChatRepository chatRepository,
    ChatMessageDelivery messageDelivery,
    SessionConnections connections,
    AccessTokenRepository tokens) : Hub
{
    public override async Task OnConnectedAsync()
    {
        var user = Context.User!;
        var tokenId = Guid.Parse(user.FindFirstValue(JwtRegisteredClaimNames.Jti)!);
        var userId = Guid.Parse(user.FindFirstValue(JwtRegisteredClaimNames.Sub)!);
        connections.Track(tokenId, Context);

        // Logout can revoke the token between HTTP authentication and tracking the connection.
        if (!await tokens.IsAllowedAsync(userId, tokenId, Context.ConnectionAborted))
            Context.Abort();
    }

    public async Task JoinConversation(string conversationId)
    {
        if (!Guid.TryParse(conversationId, out var convGuid) || !TryGetUserId(out var userId))
        {
            throw new HubException("Unauthorized or invalid conversation ID.");
        }

        if (!await chatRepository.CanUserAccessConversationAsync(convGuid, userId))
        {
            throw new HubException("Access to this conversation is denied.");
        }

        await Groups.AddToGroupAsync(
            Context.ConnectionId, ChatMessageDelivery.SubscriptionGroup(convGuid, userId));
    }

    public async Task LeaveConversation(string conversationId)
    {
        if (Guid.TryParse(conversationId, out var convGuid) && TryGetUserId(out var userId))
        {
            await Groups.RemoveFromGroupAsync(
                Context.ConnectionId, ChatMessageDelivery.SubscriptionGroup(convGuid, userId));
        }
    }

    public async Task SendMessage(string conversationId, string content)
    {
        if (!Guid.TryParse(conversationId, out var convGuid) || !TryGetUserId(out var userId))
        {
            throw new HubException("Unauthorized or invalid conversation ID.");
        }

        var saved = await chatRepository.AddMessageAsync(convGuid, userId, content);
        if (saved is null)
        {
            throw new HubException("Unable to send message to this conversation.");
        }

        await messageDelivery.DeliverAsync(saved);
    }

    private bool TryGetUserId(out Guid userId)
    {
        var raw = Context.User?.FindFirstValue(JwtRegisteredClaimNames.Sub)
            ?? Context.User?.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(raw, out userId);
    }
}
