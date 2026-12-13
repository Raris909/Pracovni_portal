using Npgsql;
using NpgsqlTypes;
using Portal.Contracts.Auth;

namespace Portal.Api.Auth;

public sealed class UserRepository(NpgsqlDataSource database) : IUserRepository
{
    public async Task<RegisterUserStatus> CreateUserAsync(
        UserResponse user,
        string passwordHash,
        CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await using var command = new NpgsqlCommand("""
            INSERT INTO portal.users (id, role_id, email, password_hash, first_name, last_name)
            VALUES ($1, (SELECT id FROM portal.roles WHERE name = $2), $3, $4, $5, $6)
            """, connection, transaction);
        command.Parameters.AddWithValue(user.Id);
        command.Parameters.AddWithValue(user.Role);
        command.Parameters.AddWithValue(user.Email);
        command.Parameters.AddWithValue(passwordHash);
        command.Parameters.AddWithValue(user.FirstName);
        command.Parameters.AddWithValue(user.LastName);

        try
        {
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation
            && exception.ConstraintName == "users_email_unique")
        {
            return RegisterUserStatus.DuplicateEmail;
        }

        if (user.Role == UserRoles.Candidate)
        {
            await using var profile = new NpgsqlCommand(
                "INSERT INTO portal.candidate_profiles (user_id) VALUES ($1)", connection, transaction);
            profile.Parameters.AddWithValue(user.Id);
            await profile.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return RegisterUserStatus.Success;
    }

    public async Task<(UserResponse? User, string? PasswordHash)> FindByEmailAsync(
        string email,
        CancellationToken cancellationToken)
    {
        await using var command = database.CreateCommand("""
            SELECT u.id, u.email, u.first_name, u.last_name, r.name, u.phone, u.password_hash
            FROM portal.users u JOIN portal.roles r ON r.id = u.role_id
            WHERE lower(u.email) = $1 AND u.is_active
            """);
        command.Parameters.AddWithValue(email.Trim().ToLowerInvariant());

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            return (null, null);

        var user = ReadUser(reader);
        var passwordHash = reader.GetString(6);
        return (user, passwordHash);
    }

    public async Task<UserResponse?> FindByIdAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using var command = database.CreateCommand("""
            SELECT u.id, u.email, u.first_name, u.last_name, r.name, u.phone
            FROM portal.users u JOIN portal.roles r ON r.id = u.role_id
            WHERE u.id = $1 AND u.is_active
            """);
        command.Parameters.AddWithValue(userId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            return null;

        return ReadUser(reader);
    }

    public async Task<(UserResponse? User, string? PasswordHash)> FindWithPasswordHashByIdAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using var command = database.CreateCommand("""
            SELECT u.id, u.email, u.first_name, u.last_name, r.name, u.phone, u.password_hash
            FROM portal.users u JOIN portal.roles r ON r.id = u.role_id
            WHERE u.id = $1 AND u.is_active
            """);
        command.Parameters.AddWithValue(userId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            return (null, null);

        var user = ReadUser(reader);
        var passwordHash = reader.GetString(6);
        return (user, passwordHash);
    }

    public async Task<UserResponse?> UpdateUserAsync(
        Guid userId,
        string firstName,
        string lastName,
        string? phone,
        CancellationToken cancellationToken)
    {
        await using var command = database.CreateCommand("""
            UPDATE portal.users u
            SET first_name = $2, last_name = $3, phone = $4
            FROM portal.roles r
            WHERE u.id = $1 AND u.is_active AND r.id = u.role_id
            RETURNING u.id, u.email, u.first_name, u.last_name, r.name, u.phone
            """);
        command.Parameters.AddWithValue(userId);
        command.Parameters.AddWithValue(firstName);
        command.Parameters.AddWithValue(lastName);
        command.Parameters.AddWithValue(NpgsqlDbType.Text, (object?)phone ?? DBNull.Value);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            return null;

        return ReadUser(reader);
    }

    public async Task<bool> TryUpdatePasswordHashAsync(
        Guid userId,
        string expectedPasswordHash,
        string newPasswordHash,
        CancellationToken cancellationToken)
    {
        await using var update = database.CreateCommand("""
            UPDATE portal.users
            SET password_hash = $3
            WHERE id = $1 AND password_hash = $2 AND is_active
            """);
        update.Parameters.AddWithValue(userId);
        update.Parameters.AddWithValue(expectedPasswordHash);
        update.Parameters.AddWithValue(newPasswordHash);
        return await update.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    public async Task<DeactivateAccountStatus> DeactivateUserAsync(
        Guid userId,
        string expectedPasswordHash,
        IReadOnlyDictionary<Guid, Guid> ownershipTransfers,
        CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        // Match company management's lock order. Two departing co-owners must not
        // both count the other as the remaining owner, even across multiple firms.
        await using var companies = new NpgsqlCommand("""
            SELECT c.id FROM portal.companies c
            JOIN portal.company_members m ON m.company_id = c.id
            WHERE m.user_id = $1 AND m.is_active
            ORDER BY c.id FOR UPDATE OF c
            """, connection, transaction);
        companies.Parameters.AddWithValue(userId);
        var lockedCompanies = new HashSet<Guid>();
        await using (var reader = await companies.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
                lockedCompanies.Add(reader.GetGuid(0));
        }

        // Creating a company or joining a team also locks this user. Check ownership
        // in a fresh statement after the lock so concurrent additions are visible.
        await using var userCommand = new NpgsqlCommand("""
            SELECT password_hash FROM portal.users WHERE id = $1 AND is_active FOR UPDATE
            """, connection, transaction);
        userCommand.Parameters.AddWithValue(userId);
        var hash = (string?)await userCommand.ExecuteScalarAsync(cancellationToken);
        if (hash is null)
            return DeactivateAccountStatus.UserNotFound;
        if (hash != expectedPasswordHash)
            return DeactivateAccountStatus.InvalidCurrentPassword;

        await using var required = new NpgsqlCommand("""
            SELECT m.company_id, m.role = 'owner' AND NOT EXISTS (
                  SELECT 1 FROM portal.company_members other
                  JOIN portal.users u ON u.id = other.user_id
                  JOIN portal.roles r ON r.id = u.role_id
                  WHERE other.company_id = m.company_id AND other.user_id <> $1
                    AND other.role = 'owner' AND other.is_active AND u.is_active AND r.name = 'company')
            FROM portal.company_members m
            WHERE m.user_id = $1 AND m.is_active
            ORDER BY m.company_id
            """, connection, transaction);
        required.Parameters.AddWithValue(userId);
        var companyIds = new List<Guid>();
        await using (var reader = await required.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                var companyId = reader.GetGuid(0);
                if (!lockedCompanies.Contains(companyId))
                    return DeactivateAccountStatus.OwnershipTransferRequired;
                if (reader.GetBoolean(1))
                    companyIds.Add(companyId);
            }
        }

        if (companyIds.Count != ownershipTransfers.Count)
            return DeactivateAccountStatus.OwnershipTransferRequired;

        foreach (var companyId in companyIds)
        {
            if (!ownershipTransfers.TryGetValue(companyId, out var memberId))
                return DeactivateAccountStatus.OwnershipTransferRequired;

            await using var promote = new NpgsqlCommand("""
                UPDATE portal.company_members m SET role = 'owner'
                FROM portal.users u JOIN portal.roles r ON r.id = u.role_id
                WHERE m.company_id = $1 AND m.id = $2 AND m.user_id <> $3
                  AND m.is_active AND m.role IN ('admin', 'recruiter')
                  AND u.id = m.user_id AND u.is_active AND r.name = 'company'
                """, connection, transaction);
            promote.Parameters.AddWithValue(companyId);
            promote.Parameters.AddWithValue(memberId);
            promote.Parameters.AddWithValue(userId);
            if (await promote.ExecuteNonQueryAsync(cancellationToken) != 1)
                return DeactivateAccountStatus.OwnershipTransferRequired;
        }

        await using var deactivate = new NpgsqlCommand("""
            UPDATE portal.users SET is_active = false WHERE id = $1
            """, connection, transaction);
        deactivate.Parameters.AddWithValue(userId);
        await deactivate.ExecuteNonQueryAsync(cancellationToken);

        await using var memberCommand = new NpgsqlCommand("""
            UPDATE portal.company_members
            SET is_active = false
            WHERE user_id = $1 AND is_active
            """, connection, transaction);
        memberCommand.Parameters.AddWithValue(userId);
        await memberCommand.ExecuteNonQueryAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return DeactivateAccountStatus.Success;
    }

    private static UserResponse ReadUser(NpgsqlDataReader reader) =>
        new(
            reader.GetGuid(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetString(4),
            reader.IsDBNull(5) ? null : reader.GetString(5));
}
