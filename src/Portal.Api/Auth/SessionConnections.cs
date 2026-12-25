using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;

namespace Portal.Api.Auth;

public sealed class SessionConnections
{
    private readonly ConcurrentDictionary<string, (Guid TokenId, HubCallerContext Connection)> connections = new();

    public void Track(Guid tokenId, HubCallerContext connection)
    {
        connections[connection.ConnectionId] = (tokenId, connection);
        connection.ConnectionAborted.Register(() => connections.TryRemove(connection.ConnectionId, out _));
    }

    public void Disconnect(Guid tokenId)
    {
        foreach (var (_, entry) in connections)
        {
            if (entry.TokenId == tokenId)
                entry.Connection.Abort();
        }
    }
}
