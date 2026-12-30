using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Portal.Api.Auth;

namespace Portal.Api.Notifications;

[Authorize]
public sealed class NotificationHub(SessionConnections connections, AccessTokenRepository tokens) : Hub
{
    public override async Task OnConnectedAsync()
    {
        var user = Context.User!;
        var userId = Guid.Parse(user.FindFirstValue(JwtRegisteredClaimNames.Sub)!);
        var tokenId = Guid.Parse(user.FindFirstValue(JwtRegisteredClaimNames.Jti)!);
        connections.Track(tokenId, Context);
        if (!await tokens.IsAllowedAsync(userId, tokenId, Context.ConnectionAborted))
        {
            Context.Abort();
            return;
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, userId.ToString(), Context.ConnectionAborted);
        // Resync only after subscription, including changes missed while disconnected.
        await Clients.Caller.SendAsync("NotificationsChanged", Context.ConnectionAborted);
    }
}
