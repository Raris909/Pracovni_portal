using Npgsql;

namespace Portal.Api.Auth;

public sealed class AccessTokenRepository(NpgsqlDataSource database)
{
    public async Task<bool> IsAllowedAsync(Guid userId, Guid tokenId, CancellationToken cancellationToken)
    {
        await using var command = database.CreateCommand("""
            SELECT EXISTS (SELECT 1 FROM portal.users WHERE id = $1 AND is_active)
               AND NOT EXISTS (SELECT 1 FROM portal.revoked_access_tokens WHERE token_id = $2)
            """);
        command.Parameters.AddWithValue(userId);
        command.Parameters.AddWithValue(tokenId);
        return (bool)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    public async Task RevokeAsync(Guid tokenId, DateTimeOffset rejectUntil)
    {
        await using var command = database.CreateCommand("""
            WITH expired AS (
                DELETE FROM portal.revoked_access_tokens
                WHERE reject_until < statement_timestamp() AND token_id <> $1
            )
            INSERT INTO portal.revoked_access_tokens (token_id, reject_until) VALUES ($1, $2)
            ON CONFLICT (token_id) DO NOTHING
            """);
        command.Parameters.AddWithValue(tokenId);
        command.Parameters.AddWithValue(rejectUntil);
        await command.ExecuteNonQueryAsync();
    }
}
