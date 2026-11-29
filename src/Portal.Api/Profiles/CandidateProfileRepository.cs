using Npgsql;
using NpgsqlTypes;
using Portal.Contracts.Profiles;

namespace Portal.Api.Profiles;

public sealed class CandidateProfileRepository(NpgsqlDataSource database) : ICandidateProfileRepository
{
    public async Task<CandidateProfileResponse?> GetProfileAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenConnectionAsync(cancellationToken);
        return await ReadProfileInternalAsync(connection, null, userId, cancellationToken);
    }

    public async Task<CandidateProfileResponse?> UpdateProfileAsync(Guid userId, UpdateCandidateProfileRequest request, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await using var userCmd = new NpgsqlCommand("""
            UPDATE portal.users SET first_name = $1, last_name = $2, phone = $3
            WHERE id = $4 AND is_active
            """, connection, transaction);
        userCmd.Parameters.AddWithValue(request.FirstName.Trim());
        userCmd.Parameters.AddWithValue(request.LastName.Trim());
        userCmd.Parameters.AddWithValue(NpgsqlDbType.Text, ToDbText(request.Phone));
        userCmd.Parameters.AddWithValue(userId);
        if (await userCmd.ExecuteNonQueryAsync(cancellationToken) == 0)
            return null;

        await using var profileCmd = new NpgsqlCommand("""
            UPDATE portal.candidate_profiles
            SET headline = $1, summary = $2, city = $3, country_code = $4, skills = $5
            WHERE user_id = $6
            """, connection, transaction);
        profileCmd.Parameters.AddWithValue(NpgsqlDbType.Text, ToDbText(request.Headline));
        profileCmd.Parameters.AddWithValue(NpgsqlDbType.Text, ToDbText(request.Summary));
        profileCmd.Parameters.AddWithValue(NpgsqlDbType.Text, ToDbText(request.City));
        profileCmd.Parameters.AddWithValue(NpgsqlDbType.Text, ToDbText(request.CountryCode?.ToUpperInvariant()));
        profileCmd.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Text, request.Skills.Select(s => s.Trim()).ToArray());
        profileCmd.Parameters.AddWithValue(userId);
        if (await profileCmd.ExecuteNonQueryAsync(cancellationToken) == 0)
            return null;

        var profile = await ReadProfileInternalAsync(connection, transaction, userId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return profile;
    }

    public async Task<IReadOnlyList<CandidateExperienceResponse>> GetExperiencesAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var command = database.CreateCommand("""
            SELECT e.id, e.employer, e.position, e.description, e.start_date, e.end_date
            FROM portal.candidate_experiences e
            JOIN portal.users u ON u.id = e.candidate_id
            WHERE e.candidate_id = $1 AND u.is_active
            ORDER BY e.start_date DESC, e.id
            """);
        command.Parameters.AddWithValue(userId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var experiences = new List<CandidateExperienceResponse>();
        while (await reader.ReadAsync(cancellationToken))
            experiences.Add(ReadExperience(reader));

        return experiences;
    }

    public async Task<CandidateExperienceResponse?> GetExperienceAsync(Guid userId, Guid experienceId, CancellationToken cancellationToken)
    {
        await using var command = database.CreateCommand("""
            SELECT e.id, e.employer, e.position, e.description, e.start_date, e.end_date
            FROM portal.candidate_experiences e
            JOIN portal.users u ON u.id = e.candidate_id
            WHERE e.id = $1 AND e.candidate_id = $2 AND u.is_active
            """);
        command.Parameters.AddWithValue(experienceId);
        command.Parameters.AddWithValue(userId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadExperience(reader) : null;
    }

    public async Task<CandidateExperienceResponse?> AddExperienceAsync(Guid userId, CandidateExperienceRequest request, CancellationToken cancellationToken)
    {
        await using var command = database.CreateCommand("""
            INSERT INTO portal.candidate_experiences (candidate_id, employer, position, description, start_date, end_date)
            SELECT p.user_id, $2, $3, $4, $5, $6
            FROM portal.candidate_profiles p
            JOIN portal.users u ON u.id = p.user_id
            WHERE p.user_id = $1 AND u.is_active
            FOR SHARE OF u
            RETURNING id, employer, position, description, start_date, end_date
            """);

        command.Parameters.AddWithValue(userId);
        command.Parameters.AddWithValue(request.Employer.Trim());
        command.Parameters.AddWithValue(request.Position.Trim());
        command.Parameters.AddWithValue(NpgsqlDbType.Text, ToDbText(request.Description));
        command.Parameters.AddWithValue(request.StartDate);
        command.Parameters.AddWithValue(NpgsqlDbType.Date, (object?)request.EndDate ?? DBNull.Value);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadExperience(reader) : null;
    }

    public async Task<CandidateExperienceResponse?> UpdateExperienceAsync(Guid userId, Guid experienceId, CandidateExperienceRequest request, CancellationToken cancellationToken)
    {
        await using var command = database.CreateCommand("""
            UPDATE portal.candidate_experiences
            SET employer = $2, position = $3, description = $4, start_date = $5, end_date = $6
            WHERE id = $1 AND candidate_id = $7
              AND EXISTS (SELECT 1 FROM portal.users u WHERE u.id = $7 AND u.is_active FOR SHARE)
            RETURNING id, employer, position, description, start_date, end_date
            """);

        command.Parameters.AddWithValue(experienceId);
        command.Parameters.AddWithValue(request.Employer.Trim());
        command.Parameters.AddWithValue(request.Position.Trim());
        command.Parameters.AddWithValue(NpgsqlDbType.Text, ToDbText(request.Description));
        command.Parameters.AddWithValue(request.StartDate);
        command.Parameters.AddWithValue(NpgsqlDbType.Date, (object?)request.EndDate ?? DBNull.Value);
        command.Parameters.AddWithValue(userId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadExperience(reader) : null;
    }

    public async Task<bool> RemoveExperienceAsync(Guid userId, Guid experienceId, CancellationToken cancellationToken)
    {
        await using var command = database.CreateCommand("""
            DELETE FROM portal.candidate_experiences
            WHERE id = $1 AND candidate_id = $2
              AND EXISTS (SELECT 1 FROM portal.users u WHERE u.id = $2 AND u.is_active FOR SHARE)
            """);
        command.Parameters.AddWithValue(experienceId);
        command.Parameters.AddWithValue(userId);

        return await command.ExecuteNonQueryAsync(cancellationToken) > 0;
    }

    public async Task<IReadOnlyList<CandidateEducationResponse>> GetEducationAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var command = database.CreateCommand("""
            SELECT e.id, e.school, e.field_of_study, e.degree, e.start_date, e.end_date
            FROM portal.candidate_education e
            JOIN portal.users u ON u.id = e.candidate_id
            WHERE e.candidate_id = $1 AND u.is_active
            ORDER BY e.start_date DESC, e.id
            """);
        command.Parameters.AddWithValue(userId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var education = new List<CandidateEducationResponse>();
        while (await reader.ReadAsync(cancellationToken))
            education.Add(ReadEducation(reader));

        return education;
    }

    public async Task<CandidateEducationResponse?> GetEducationByIdAsync(Guid userId, Guid educationId, CancellationToken cancellationToken)
    {
        await using var command = database.CreateCommand("""
            SELECT e.id, e.school, e.field_of_study, e.degree, e.start_date, e.end_date
            FROM portal.candidate_education e
            JOIN portal.users u ON u.id = e.candidate_id
            WHERE e.id = $1 AND e.candidate_id = $2 AND u.is_active
            """);
        command.Parameters.AddWithValue(educationId);
        command.Parameters.AddWithValue(userId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadEducation(reader) : null;
    }

    public async Task<CandidateEducationResponse?> AddEducationAsync(Guid userId, CandidateEducationRequest request, CancellationToken cancellationToken)
    {
        await using var command = database.CreateCommand("""
            INSERT INTO portal.candidate_education (candidate_id, school, field_of_study, degree, start_date, end_date)
            SELECT p.user_id, $2, $3, $4, $5, $6
            FROM portal.candidate_profiles p
            JOIN portal.users u ON u.id = p.user_id
            WHERE p.user_id = $1 AND u.is_active
            FOR SHARE OF u
            RETURNING id, school, field_of_study, degree, start_date, end_date
            """);

        command.Parameters.AddWithValue(userId);
        command.Parameters.AddWithValue(request.School.Trim());
        command.Parameters.AddWithValue(NpgsqlDbType.Text, ToDbText(request.FieldOfStudy));
        command.Parameters.AddWithValue(NpgsqlDbType.Text, ToDbText(request.Degree));
        command.Parameters.AddWithValue(request.StartDate);
        command.Parameters.AddWithValue(NpgsqlDbType.Date, (object?)request.EndDate ?? DBNull.Value);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadEducation(reader) : null;
    }

    public async Task<CandidateEducationResponse?> UpdateEducationAsync(Guid userId, Guid educationId, CandidateEducationRequest request, CancellationToken cancellationToken)
    {
        await using var command = database.CreateCommand("""
            UPDATE portal.candidate_education
            SET school = $2, field_of_study = $3, degree = $4, start_date = $5, end_date = $6
            WHERE id = $1 AND candidate_id = $7
              AND EXISTS (SELECT 1 FROM portal.users u WHERE u.id = $7 AND u.is_active FOR SHARE)
            RETURNING id, school, field_of_study, degree, start_date, end_date
            """);

        command.Parameters.AddWithValue(educationId);
        command.Parameters.AddWithValue(request.School.Trim());
        command.Parameters.AddWithValue(NpgsqlDbType.Text, ToDbText(request.FieldOfStudy));
        command.Parameters.AddWithValue(NpgsqlDbType.Text, ToDbText(request.Degree));
        command.Parameters.AddWithValue(request.StartDate);
        command.Parameters.AddWithValue(NpgsqlDbType.Date, (object?)request.EndDate ?? DBNull.Value);
        command.Parameters.AddWithValue(userId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadEducation(reader) : null;
    }

    public async Task<bool> RemoveEducationAsync(Guid userId, Guid educationId, CancellationToken cancellationToken)
    {
        await using var command = database.CreateCommand("""
            DELETE FROM portal.candidate_education
            WHERE id = $1 AND candidate_id = $2
              AND EXISTS (SELECT 1 FROM portal.users u WHERE u.id = $2 AND u.is_active FOR SHARE)
            """);
        command.Parameters.AddWithValue(educationId);
        command.Parameters.AddWithValue(userId);

        return await command.ExecuteNonQueryAsync(cancellationToken) > 0;
    }

    private static async Task<CandidateProfileResponse?> ReadProfileInternalAsync(
        NpgsqlConnection connection, NpgsqlTransaction? transaction, Guid userId, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("""
        SELECT u.id, u.email, u.first_name, u.last_name, u.phone,
               p.headline, p.summary, p.city, p.country_code, p.skills, p.current_cv_id, p.created_at, p.updated_at
        FROM portal.users u
        JOIN portal.candidate_profiles p ON p.user_id = u.id
        WHERE u.id = @userId AND u.is_active;

        SELECT e.id, e.employer, e.position, e.description, e.start_date, e.end_date
        FROM portal.candidate_experiences e
        JOIN portal.users u ON u.id = e.candidate_id
        WHERE e.candidate_id = @userId AND u.is_active
        ORDER BY e.start_date DESC, e.id;

        SELECT e.id, e.school, e.field_of_study, e.degree, e.start_date, e.end_date
        FROM portal.candidate_education e
        JOIN portal.users u ON u.id = e.candidate_id
        WHERE e.candidate_id = @userId AND u.is_active
        ORDER BY e.start_date DESC, e.id;
        """, connection, transaction);

        command.Parameters.AddWithValue("userId", userId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        if (!await reader.ReadAsync(cancellationToken))
            return null;

        var email = reader.GetString(1);
        var firstName = reader.GetString(2);
        var lastName = reader.GetString(3);
        var phone = reader.IsDBNull(4) ? null : reader.GetString(4);
        var headline = reader.IsDBNull(5) ? null : reader.GetString(5);
        var summary = reader.IsDBNull(6) ? null : reader.GetString(6);
        var city = reader.IsDBNull(7) ? null : reader.GetString(7);
        var countryCode = reader.IsDBNull(8) ? null : reader.GetString(8);
        var skills = reader.GetFieldValue<string[]>(9);
        var cvId = reader.IsDBNull(10) ? (Guid?)null : reader.GetGuid(10);
        var createdAt = reader.GetFieldValue<DateTimeOffset>(11);
        var updatedAt = reader.GetFieldValue<DateTimeOffset>(12);

        await reader.NextResultAsync(cancellationToken);
        var experiences = new List<CandidateExperienceResponse>();
        while (await reader.ReadAsync(cancellationToken))
            experiences.Add(ReadExperience(reader));

        await reader.NextResultAsync(cancellationToken);
        var education = new List<CandidateEducationResponse>();
        while (await reader.ReadAsync(cancellationToken))
            education.Add(ReadEducation(reader));

        return new CandidateProfileResponse(userId, email, firstName, lastName, phone,
            headline, summary, city, countryCode, skills, experiences, education, cvId, createdAt, updatedAt);
    }

    private static object ToDbText(string? value) =>
        string.IsNullOrWhiteSpace(value) ? DBNull.Value : value.Trim();

    private static CandidateExperienceResponse ReadExperience(NpgsqlDataReader reader) => new(
        reader.GetGuid(0), reader.GetString(1), reader.GetString(2),
        reader.IsDBNull(3) ? null : reader.GetString(3),
        reader.GetFieldValue<DateOnly>(4),
        reader.IsDBNull(5) ? null : reader.GetFieldValue<DateOnly>(5));

    private static CandidateEducationResponse ReadEducation(NpgsqlDataReader reader) => new(
        reader.GetGuid(0), reader.GetString(1),
        reader.IsDBNull(2) ? null : reader.GetString(2),
        reader.IsDBNull(3) ? null : reader.GetString(3),
        reader.GetFieldValue<DateOnly>(4),
        reader.IsDBNull(5) ? null : reader.GetFieldValue<DateOnly>(5));
}
