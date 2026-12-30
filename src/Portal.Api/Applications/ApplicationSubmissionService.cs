using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Portal.Contracts.Applications;

namespace Portal.Api.Applications;

public sealed class ApplicationSubmissionService(NpgsqlDataSource dataSource) : IApplicationSubmissionService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<SubmittedApplicationResult> SubmitApplicationAsync(
        Guid candidateId,
        Guid jobOfferId,
        string? coverMessage,
        IReadOnlyList<Guid>? documentIds,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var db = new Db(connection, transaction, cancellationToken);

        // The candidate's profile data is frozen into the application, so later profile edits do not change it.
        await EnsureProfileExistsAsync(db, candidateId);
        var profile = await LoadProfileAsync(db, candidateId);
        var experiences = await LoadExperiencesAsync(db, candidateId);
        var education = await LoadEducationAsync(db, candidateId);
        var snapshot = ToSnapshot(profile, experiences, education);
        var documents = ChooseDocuments(documentIds, profile.CurrentCvId);

        var companyId = await GetOpenOfferCompanyAsync(db, jobOfferId);
        await VerifyDocumentsAsync(db, candidateId, documents);

        var cover = string.IsNullOrWhiteSpace(coverMessage) ? null : coverMessage.Trim();
        var saved = await InsertApplicationAsync(db, jobOfferId, companyId, candidateId, cover, snapshot);
        await AttachDocumentsAsync(db, saved.Id, candidateId, documents);
        await CreateStagesAsync(db, saved.Id, jobOfferId, companyId);
        await CreateConversationAsync(db, saved.Id, companyId, candidateId);

        await transaction.CommitAsync(cancellationToken);

        return new SubmittedApplicationResult(
            Id: saved.Id,
            JobOfferId: jobOfferId,
            CompanyId: companyId,
            CandidateId: candidateId,
            Status: ApplicationStatuses.Submitted,
            CoverMessage: cover,
            ProfileSnapshot: snapshot,
            AttachedDocumentIds: documents.ToList(),
            SubmittedAt: saved.SubmittedAt,
            UpdatedAt: saved.UpdatedAt);
    }

    // ---- Candidate profile -------------------------------------------------------------------------------

    // Creates an empty profile row for an active user who has none yet (no-op otherwise).
    private static Task EnsureProfileExistsAsync(Db db, Guid candidateId) => db.ExecuteAsync(
        """
        INSERT INTO portal.candidate_profiles (user_id)
        SELECT id FROM portal.users WHERE id = @CandidateId AND is_active = true
        ON CONFLICT (user_id) DO NOTHING;
        """,
        P("CandidateId", candidateId));

    private static async Task<ProfileRow> LoadProfileAsync(Db db, Guid candidateId)
    {
        var rows = await db.QueryAsync(
            """
            SELECT u.first_name, u.last_name, u.email, u.phone,
                   p.headline, p.summary, p.city, p.country_code, p.skills, p.current_cv_id
            FROM portal.users u
            JOIN portal.candidate_profiles p ON p.user_id = u.id
            WHERE u.id = @CandidateId AND u.is_active = true;
            """,
            r => new ProfileRow(
                r.GetString(0), r.GetString(1), r.GetString(2), Text(r, 3),
                Text(r, 4), Text(r, 5), Text(r, 6), Text(r, 7),
                r.GetFieldValue<string[]>(8), r.IsDBNull(9) ? null : r.GetGuid(9)),
            P("CandidateId", candidateId));

        return rows.Count > 0
            ? rows[0]
            : throw new ApplicationSubmissionException(
                ApplicationSubmissionErrorKind.CandidateProfileNotFound, "Candidate profile was not found.");
    }

    private static Task<List<ApplicationExperienceSnapshot>> LoadExperiencesAsync(Db db, Guid candidateId) =>
        db.QueryAsync(
            """
            SELECT employer, position, description, start_date, end_date
            FROM portal.candidate_experiences
            WHERE candidate_id = @CandidateId
            ORDER BY start_date DESC;
            """,
            r => new ApplicationExperienceSnapshot(
                Employer: r.GetString(0),
                Position: r.GetString(1),
                Description: Text(r, 2),
                StartDate: r.GetFieldValue<DateOnly>(3),
                EndDate: OptionalDate(r, 4)),
            P("CandidateId", candidateId));

    private static Task<List<ApplicationEducationSnapshot>> LoadEducationAsync(Db db, Guid candidateId) =>
        db.QueryAsync(
            """
            SELECT school, field_of_study, degree, start_date, end_date
            FROM portal.candidate_education
            WHERE candidate_id = @CandidateId
            ORDER BY start_date DESC;
            """,
            r => new ApplicationEducationSnapshot(
                School: r.GetString(0),
                FieldOfStudy: Text(r, 1),
                Degree: Text(r, 2),
                StartDate: r.GetFieldValue<DateOnly>(3),
                EndDate: OptionalDate(r, 4)),
            P("CandidateId", candidateId));

    private static ApplicationProfileSnapshot ToSnapshot(
        ProfileRow p,
        List<ApplicationExperienceSnapshot> experiences,
        List<ApplicationEducationSnapshot> education) =>
        new(FirstName: p.FirstName,
            LastName: p.LastName,
            Email: p.Email,
            Phone: p.Phone,
            Headline: p.Headline,
            Summary: p.Summary,
            City: p.City,
            CountryCode: p.CountryCode,
            Skills: p.Skills,
            Experiences: experiences,
            Education: education);

    // ---- Validation --------------------------------------------------------------------------------------

    // The documents the candidate chose; when none are chosen, the current CV is used.
    private static HashSet<Guid> ChooseDocuments(IReadOnlyList<Guid>? documentIds, Guid? currentCvId)
    {
        if (documentIds is { Count: > 0 })
        {
            return documentIds.Where(id => id != Guid.Empty).ToHashSet();
        }

        return currentCvId.HasValue ? [currentCvId.Value] : [];
    }

    //Returns the company of the offer, or fails when the offer is missing, unpublished or expired.
    private static async Task<Guid> GetOpenOfferCompanyAsync(Db db, Guid jobOfferId)
    {
        var rows = await db.QueryAsync(
            "SELECT company_id, status, application_deadline FROM portal.job_offers WHERE id = @JobOfferId;",
            r => (CompanyId: r.GetGuid(0),
                  Status: r.GetString(1),
                  Deadline: r.IsDBNull(2) ? (DateTimeOffset?)null : r.GetFieldValue<DateTimeOffset>(2)),
            P("JobOfferId", jobOfferId));

        if (rows.Count == 0)
        {
            throw new ApplicationSubmissionException(
                ApplicationSubmissionErrorKind.JobOfferNotFoundOrNotOpen, "Job offer was not found.");
        }

        var offer = rows[0];
        if (offer.Status != "published" || offer.Deadline < DateTimeOffset.UtcNow)
        {
            throw new ApplicationSubmissionException(
                ApplicationSubmissionErrorKind.JobOfferNotFoundOrNotOpen, "Job offer is not open for applications.");
        }

        return offer.CompanyId;
    }

    // At least one document (the CV) is required and every document must belong to the candidate.
    private static async Task VerifyDocumentsAsync(Db db, Guid candidateId, HashSet<Guid> documents)
    {
        if (documents.Count == 0)
        {
            throw new ApplicationSubmissionException(
                ApplicationSubmissionErrorKind.CvRequired,
                "Pro odeslání přihlášky je nutné nahrát a přiložit životopis.");
        }

        // Counts the candidate's own documents among the selected ones (= ANY(array) means "is in the list").
        var owned = (long)(await db.ScalarAsync(
            "SELECT COUNT(*) FROM portal.candidate_documents WHERE candidate_id = @CandidateId AND id = ANY(@DocIds);",
            P("CandidateId", candidateId),
            new NpgsqlParameter("DocIds", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = documents.ToArray() }))!;

        if (owned != documents.Count)
        {
            throw new ApplicationSubmissionException(
                ApplicationSubmissionErrorKind.InvalidDocumentSelection,
                "One or more selected documents do not exist or do not belong to the current user.");
        }
    }

    // ---- Saving the application --------------------------------------------------------------------------

    private static async Task<(Guid Id, DateTimeOffset SubmittedAt, DateTimeOffset UpdatedAt)> InsertApplicationAsync(
        Db db,
        Guid jobOfferId,
        Guid companyId,
        Guid candidateId,
        string? coverMessage,
        ApplicationProfileSnapshot snapshot)
    {
        try
        {
            // RETURNING gives back the values generated by the database (id and timestamps).
            var rows = await db.QueryAsync(
                """
                INSERT INTO portal.applications (job_offer_id, company_id, candidate_id, status, cover_message, profile_snapshot)
                VALUES (@JobOfferId, @CompanyId, @CandidateId, 'submitted', @CoverMessage, @ProfileSnapshot)
                RETURNING id, submitted_at, updated_at;
                """,
                r => (r.GetGuid(0), r.GetFieldValue<DateTimeOffset>(1), r.GetFieldValue<DateTimeOffset>(2)),
                P("JobOfferId", jobOfferId),
                P("CompanyId", companyId),
                P("CandidateId", candidateId),
                P("CoverMessage", coverMessage),
                new NpgsqlParameter("ProfileSnapshot", NpgsqlDbType.Jsonb)
                {
                    Value = JsonSerializer.Serialize(snapshot, JsonOptions)
                });

            return rows[0];
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            // A candidate may apply to a job offer only once (unique constraint on offer + candidate).
            throw new ApplicationSubmissionException(
                ApplicationSubmissionErrorKind.AlreadyApplied,
                "You have already submitted an application for this job offer.");
        }
    }

    private static async Task AttachDocumentsAsync(Db db, Guid applicationId, Guid candidateId, HashSet<Guid> documents)
    {
        foreach (var documentId in documents)
        {
            await db.ExecuteAsync(
                """
                INSERT INTO portal.application_documents (application_id, document_id, candidate_id)
                VALUES (@ApplicationId, @DocumentId, @CandidateId);
                """,
                P("ApplicationId", applicationId), P("DocumentId", documentId), P("CandidateId", candidateId));
        }
    }

    // Every recruitment stage of the offer starts as 'pending' for the new application.
    private static Task CreateStagesAsync(Db db, Guid applicationId, Guid jobOfferId, Guid companyId) => db.ExecuteAsync(
        """
        INSERT INTO portal.application_stages (application_id, stage_id, job_offer_id, company_id, status)
        SELECT @ApplicationId, id, @JobOfferId, @CompanyId, 'pending'
        FROM portal.recruitment_stages
        WHERE job_offer_id = @JobOfferId;
        """,
        P("ApplicationId", applicationId), P("JobOfferId", jobOfferId), P("CompanyId", companyId));

    // One chat conversation exists per application; messages are added to it later.
    private static Task CreateConversationAsync(Db db, Guid applicationId, Guid companyId, Guid candidateId) =>
        db.ExecuteAsync(
            """
            INSERT INTO portal.conversations (application_id, company_id, candidate_id)
            VALUES (@ApplicationId, @CompanyId, @CandidateId);
            """,
            P("ApplicationId", applicationId), P("CompanyId", companyId), P("CandidateId", candidateId));

    // ---- Helpers -----------------------------------------------------------------------------------------

    private static NpgsqlParameter P(string name, object? value) => new(name, value ?? DBNull.Value);

    private static string? Text(NpgsqlDataReader r, int index) => r.IsDBNull(index) ? null : r.GetString(index);

    private static DateOnly? OptionalDate(NpgsqlDataReader r, int index) =>
        r.IsDBNull(index) ? null : r.GetFieldValue<DateOnly>(index);

    private sealed record ProfileRow(
        string FirstName,
        string LastName,
        string Email,
        string? Phone,
        string? Headline,
        string? Summary,
        string? City,
        string? CountryCode,
        string[] Skills,
        Guid? CurrentCvId);

    // Runs parameterised SQL commands inside the submission transaction.
    private sealed class Db(NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken ct)
    {
        public async Task<int> ExecuteAsync(string sql, params NpgsqlParameter[] parameters)
        {
            await using var command = Create(sql, parameters);
            return await command.ExecuteNonQueryAsync(ct);
        }

        public async Task<object?> ScalarAsync(string sql, params NpgsqlParameter[] parameters)
        {
            await using var command = Create(sql, parameters);
            return await command.ExecuteScalarAsync(ct);
        }

        public async Task<List<T>> QueryAsync<T>(
            string sql, Func<NpgsqlDataReader, T> map, params NpgsqlParameter[] parameters)
        {
            await using var command = Create(sql, parameters);
            await using var reader = await command.ExecuteReaderAsync(ct);
            var rows = new List<T>();
            while (await reader.ReadAsync(ct))
            {
                rows.Add(map(reader));
            }

            return rows;
        }

        private NpgsqlCommand Create(string sql, NpgsqlParameter[] parameters)
        {
            var command = new NpgsqlCommand(sql, connection, transaction);
            command.Parameters.AddRange(parameters);
            return command;
        }
    }
}
