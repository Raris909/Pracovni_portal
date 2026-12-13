using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Portal.Contracts.Auth;
using Portal.Contracts.Companies;

namespace Portal.IntegrationTests;

public sealed class CompanyMemberTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task OwnerCanAddUpdateRemoveAndReactivateMember()
    {
        using var owner = fixture.CreateClient();
        var company = await RegisterCompanyAsync(owner);
        using var recruiter = fixture.CreateClient();
        var user = await RegisterAsync(recruiter);
        var path = MembersPath(company);

        var response = await owner.PostAsJsonAsync(path, new AddCompanyMemberRequest
        {
            Email = user.Email.ToUpperInvariant()
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var member = (await response.Content.ReadFromJsonAsync<CompanyMemberResponse>())!;
        Assert.NotEqual(Guid.Empty, member.Id);
        Assert.Equal(new CompanyMemberResponse(member.Id, company.Company.Id, user.Id,
            user.Email, user.FirstName, user.LastName, CompanyMemberRoles.Recruiter, true,
            member.CreatedAt, member.CreatedAt), member);
        Assert.NotEqual(default, member.CreatedAt);
        Assert.Equal(path, response.Headers.Location?.AbsolutePath);
        var listed = (await recruiter.GetFromJsonAsync<CompanyMemberResponse[]>(response.Headers.Location))!;
        Assert.Equal(2, listed.Length);
        Assert.Contains(member, listed);
        Assert.Contains(company.Membership, listed);
        Assert.Equal(member, (await recruiter.GetFromJsonAsync<CompanyMembershipResponse>($"/api/companies/{company.Company.Id}"))!.Membership);

        var updatedResponse = await owner.PatchAsJsonAsync($"{path}/{member.Id}", new UpdateCompanyMemberRequest
        {
            Role = CompanyMemberRoles.Admin
        });
        Assert.Equal(HttpStatusCode.OK, updatedResponse.StatusCode);
        var updated = (await updatedResponse.Content.ReadFromJsonAsync<CompanyMemberResponse>())!;
        Assert.Equal(member with { Role = CompanyMemberRoles.Admin, UpdatedAt = updated.UpdatedAt }, updated);
        Assert.True(updated.UpdatedAt >= member.UpdatedAt);

        Assert.Equal(HttpStatusCode.NoContent, (await owner.DeleteAsync($"{path}/{member.Id}")).StatusCode);
        Assert.Single((await owner.GetFromJsonAsync<CompanyMemberResponse[]>(path))!);
        Assert.Equal(HttpStatusCode.NotFound, (await recruiter.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await recruiter.GetAsync($"/api/companies/{company.Company.Id}")).StatusCode);
        Assert.Empty((await recruiter.GetFromJsonAsync<CompanyMembershipResponse[]>("/api/companies"))!);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.DeleteAsync($"{path}/{member.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.PatchAsJsonAsync($"{path}/{member.Id}",
            new UpdateCompanyMemberRequest { Role = CompanyMemberRoles.Admin })).StatusCode);

        var reactivated = await AddAsync(owner, path, user.Email);
        Assert.Equal(member with { UpdatedAt = reactivated.UpdatedAt }, reactivated);
        Assert.Equal(2, (await recruiter.GetFromJsonAsync<CompanyMemberResponse[]>(path))!.Length);
    }

    [Fact]
    public async Task AdminCanManageTeamAndDemotionImmediatelyRevokesManagement()
    {
        using var owner = fixture.CreateClient();
        var company = await RegisterCompanyAsync(owner);
        var path = MembersPath(company);
        using var admin = fixture.CreateClient();
        var adminUser = await RegisterAsync(admin);
        var adminMember = await AddAsync(owner, path, adminUser.Email, CompanyMemberRoles.Admin);
        using var recruiter = fixture.CreateClient();
        var recruiterUser = await RegisterAsync(recruiter);

        var member = await AddAsync(admin, path, recruiterUser.Email);
        Assert.Equal(HttpStatusCode.OK, (await admin.PatchAsJsonAsync($"{path}/{member.Id}",
            new UpdateCompanyMemberRequest { Role = CompanyMemberRoles.Admin })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"{path}/{member.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.PatchAsJsonAsync($"{path}/{adminMember.Id}",
            new UpdateCompanyMemberRequest { Role = CompanyMemberRoles.Recruiter })).StatusCode);

        await AssertManagementDeniedAsync(admin, path, adminMember, HttpStatusCode.Forbidden);
        Assert.Equal(2, (await admin.GetFromJsonAsync<CompanyMemberResponse[]>(path))!.Length);

        Assert.Equal(HttpStatusCode.NoContent, (await owner.DeleteAsync($"{path}/{adminMember.Id}")).StatusCode);
        await AssertManagementDeniedAsync(admin, path, adminMember, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task OwnerMembershipCannotBeChangedOrRemoved()
    {
        using var owner = fixture.CreateClient();
        var company = await RegisterCompanyAsync(owner);
        var path = MembersPath(company);
        using var admin = fixture.CreateClient();
        var user = await RegisterAsync(admin);
        await AddAsync(owner, path, user.Email, CompanyMemberRoles.Admin);

        foreach (var actor in new[] { owner, admin })
            await AssertManagementDeniedAsync(actor, path, company.Membership, HttpStatusCode.Conflict);

        Assert.Equal(company.Membership, (await owner.GetFromJsonAsync<CompanyMembershipResponse>($"/api/companies/{company.Company.Id}"))!.Membership);
    }

    [Fact]
    public async Task DuplicateConcurrentAddsCreateOneMemberWithoutChangingRole()
    {
        using var owner = fixture.CreateClient();
        var company = await RegisterCompanyAsync(owner);
        var path = MembersPath(company);
        using var memberClient = fixture.CreateClient();
        var user = await RegisterAsync(memberClient);
        var request = new AddCompanyMemberRequest { Email = user.Email, Role = CompanyMemberRoles.Admin };

        var responses = await Task.WhenAll(owner.PostAsJsonAsync(path, request), owner.PostAsJsonAsync(path, request));
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Created);
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsJsonAsync(path,
            new AddCompanyMemberRequest { Email = user.Email })).StatusCode);
        var members = (await owner.GetFromJsonAsync<CompanyMemberResponse[]>(path))!;
        Assert.Equal(2, members.Length);
        Assert.Equal(CompanyMemberRoles.Admin, Assert.Single(members, member => member.UserId == user.Id).Role);
    }

    [Fact]
    public async Task CompanyAndMemberIdsCannotBeUsedAcrossCompanies()
    {
        using var owner = fixture.CreateClient();
        var first = await RegisterCompanyAsync(owner);
        var second = await CreateCompanyAsync(owner);
        var firstPath = MembersPath(first);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.PatchAsJsonAsync($"{firstPath}/{second.Membership.Id}",
            new UpdateCompanyMemberRequest { Role = CompanyMemberRoles.Admin })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.DeleteAsync($"{firstPath}/{second.Membership.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.DeleteAsync($"{firstPath}/{Guid.NewGuid()}")).StatusCode);

        using var outsider = fixture.CreateClient();
        await RegisterAsync(outsider);
        foreach (var path in new[] { firstPath, $"/api/companies/{Guid.NewGuid()}/members" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync(path)).StatusCode);
            await AssertManagementDeniedAsync(outsider, path, first.Membership, HttpStatusCode.NotFound);
        }
    }

    [Theory]
    [InlineData("UPDATE portal.users SET is_active = false WHERE id = $1", HttpStatusCode.Unauthorized)]
    [InlineData("UPDATE portal.users SET role_id = (SELECT id FROM portal.roles WHERE name = 'candidate') WHERE id = $1", HttpStatusCode.NotFound)]
    public async Task CurrentAccountStateIsCheckedForEveryTeamOperation(string update, HttpStatusCode expected)
    {
        using var owner = fixture.CreateClient();
        var company = await RegisterCompanyAsync(owner);
        var path = MembersPath(company);
        await fixture.QueryAsync(update, company.Membership.UserId);

        Assert.Equal(expected, (await owner.GetAsync(path)).StatusCode);
        await AssertManagementDeniedAsync(owner, path, company.Membership, expected);
    }

    [Fact]
    public async Task OnlyExistingActiveCompanyAccountsCanBeAdded()
    {
        using var owner = fixture.CreateClient();
        var company = await RegisterCompanyAsync(owner);
        var path = MembersPath(company);
        using var candidateClient = fixture.CreateClient();
        var candidate = await RegisterAsync(candidateClient, UserRoles.Candidate);
        using var inactiveClient = fixture.CreateClient();
        var inactive = await RegisterAsync(inactiveClient);
        await fixture.QueryAsync("UPDATE portal.users SET is_active = false WHERE id = $1", inactive.Id);

        foreach (var email in new[] { candidate.Email, inactive.Email, "missing@example.com" })
            Assert.Equal(HttpStatusCode.NotFound, (await owner.PostAsJsonAsync(path,
                new AddCompanyMemberRequest { Email = email })).StatusCode);

        Assert.Single((await owner.GetFromJsonAsync<CompanyMemberResponse[]>(path))!);
    }

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData(UserRoles.Candidate, HttpStatusCode.Forbidden)]
    public async Task AnonymousAndCandidateRequestsAreRejected(string? role, HttpStatusCode status)
    {
        using var owner = fixture.CreateClient();
        var company = await RegisterCompanyAsync(owner);
        using var client = fixture.CreateClient();
        if (role is not null)
            await RegisterAsync(client, role);

        var path = MembersPath(company);
        Assert.Equal(status, (await client.GetAsync(path)).StatusCode);
        await AssertManagementDeniedAsync(client, path, company.Membership, status);
    }

    [Theory]
    [InlineData("email", "invalid")]
    [InlineData("email", "")]
    [InlineData("email", null)]
    [InlineData("role", "owner")]
    [InlineData("role", "invalid")]
    [InlineData("role", "")]
    [InlineData("role", null)]
    public async Task InvalidMemberDataIsRejected(string field, string? value)
    {
        using var owner = fixture.CreateClient();
        var company = await RegisterCompanyAsync(owner);
        var path = MembersPath(company);
        var request = new Dictionary<string, string?>
        {
            ["email"] = "hr@example.com",
            ["role"] = CompanyMemberRoles.Recruiter,
            [field] = value
        };
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsJsonAsync(path, request)).StatusCode);
        if (field == "role")
            Assert.Equal(HttpStatusCode.BadRequest, (await owner.PatchAsJsonAsync($"{path}/{company.Membership.Id}", request)).StatusCode);
        Assert.Single((await owner.GetFromJsonAsync<CompanyMemberResponse[]>(path))!);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RemovalPreservesOfferApplicationAndInterviewReferences(bool deactivateAccount)
    {
        using var owner = fixture.CreateClient();
        var company = await RegisterCompanyAsync(owner);
        var path = MembersPath(company);
        using var recruiter = fixture.CreateClient();
        var user = await RegisterAsync(recruiter);
        var member = await AddAsync(owner, path, user.Email);
        using var candidateClient = fixture.CreateClient();
        var candidate = await RegisterAsync(candidateClient, UserRoles.Candidate);
        var offerId = (Guid)(await fixture.QueryAsync("""
            INSERT INTO portal.job_offers (company_id, created_by_member_id, title, description, work_mode, employment_type)
            VALUES ($1, $2, 'Test offer', 'Description', 'remote', 'full_time') RETURNING id
            """, company.Company.Id, member.Id))!;
        var applicationId = await fixture.QueryAsync("""
            INSERT INTO portal.applications (job_offer_id, company_id, candidate_id, assigned_member_id, profile_snapshot)
            VALUES ($1, $2, $3, $4, '{}') RETURNING id
            """, offerId, company.Company.Id, candidate.Id, member.Id);

        var slotId = await fixture.QueryAsync("""
            WITH stage AS (
                INSERT INTO portal.recruitment_stages (job_offer_id, name, kind, position)
                VALUES ($1, 'Interview', 'interview', 1) RETURNING id
            )
            INSERT INTO portal.interview_slots (job_offer_id, company_id, stage_id, interviewer_member_id, starts_at, ends_at)
            SELECT $1, $2, id, $3, now() + interval '1 day', now() + interval '25 hours' FROM stage RETURNING id
            """, offerId, company.Company.Id, member.Id);
        var removal = deactivateAccount ? await DeactivateAsync(recruiter) : await owner.DeleteAsync($"{path}/{member.Id}");
        Assert.Equal(HttpStatusCode.NoContent, removal.StatusCode);
        var remaining = Assert.Single((await owner.GetFromJsonAsync<CompanyMemberResponse[]>(path))!);
        Assert.Equal(CompanyMemberRoles.Owner, remaining.Role);
        Assert.Equal(member.Id, await fixture.QueryAsync("SELECT interviewer_member_id FROM portal.interview_slots WHERE id = $1", slotId!));
        Assert.Equal(member.Id, await fixture.QueryAsync("SELECT created_by_member_id FROM portal.job_offers WHERE id = $1", offerId));
        Assert.Equal(member.Id, await fixture.QueryAsync("SELECT assigned_member_id FROM portal.applications WHERE id = $1", applicationId!));
        Assert.Equal(false, await fixture.QueryAsync("SELECT is_active FROM portal.company_members WHERE id = $1", member.Id));
    }

    [Fact]
    public async Task SoleOwnerCannotLeaveWithoutAValidSuccessor()
    {
        using var owner = fixture.CreateClient();
        var company = await RegisterCompanyAsync(owner);
        var id = company.Company.Id;
        var path = MembersPath(company);
        Assert.Equal(HttpStatusCode.Conflict, (await DeactivateAsync(owner)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await DeactivateAsync(owner, new() { [id] = company.Membership.Id })).StatusCode);

        using var admin = fixture.CreateClient();
        var adminUser = await RegisterAsync(admin);
        var member = await AddAsync(owner, path, adminUser.Email, CompanyMemberRoles.Admin);
        Assert.Equal(HttpStatusCode.Conflict, (await DeactivateAsync(owner)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await DeactivateAsync(admin, new() { [id] = member.Id })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.DeleteAsync($"{path}/{member.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await DeactivateAsync(owner, new() { [id] = member.Id })).StatusCode);
        Assert.Equal(company.Membership, Assert.Single((await owner.GetFromJsonAsync<CompanyMemberResponse[]>(path))!));
    }

    [Fact]
    public async Task InactiveOwnerDoesNotCountAndCannotReceiveOwnership()
    {
        using var owner = fixture.CreateClient();
        var company = await RegisterCompanyAsync(owner);
        using var other = fixture.CreateClient();
        var member = await AddAsync(owner, MembersPath(company), (await RegisterAsync(other)).Email);
        await fixture.QueryAsync("UPDATE portal.users SET is_active = false WHERE id = $1", member.UserId);
        Assert.Equal(HttpStatusCode.Conflict,
            (await DeactivateAsync(owner, new() { [company.Company.Id] = member.Id })).StatusCode);
        await fixture.QueryAsync("UPDATE portal.company_members SET role = 'owner' WHERE id = $1", member.Id);
        Assert.Equal(HttpStatusCode.Conflict, (await DeactivateAsync(owner)).StatusCode);
        Assert.Single((await owner.GetFromJsonAsync<CompanyMemberResponse[]>(MembersPath(company)))!);
    }

    [Fact]
    public async Task TransfersAllCompaniesOrNoneAndPreservesPublishedOffers()
    {
        using var owner = fixture.CreateClient();
        var firms = new[] { await RegisterCompanyAsync(owner), await CreateCompanyAsync(owner) }
            .OrderBy(c => c.Company.Id).ToArray();
        using var next = fixture.CreateClient();
        var email = (await RegisterAsync(next)).Email;
        var first = await AddAsync(owner, MembersPath(firms[0]), email);
        var second = await AddAsync(owner, MembersPath(firms[1]), email, CompanyMemberRoles.Admin);
        var jobId = await fixture.QueryAsync("""
            INSERT INTO portal.job_offers (company_id, created_by_member_id, title, description, work_mode,
                employment_type, status, published_at)
            VALUES ($1, $2, 'Test', 'Description', 'remote', 'full_time', 'published', now()) RETURNING id
            """, first.CompanyId, firms[0].Membership.Id);

        var transfers = new Dictionary<Guid, Guid> { [first.CompanyId] = first.Id };
        Assert.Equal(HttpStatusCode.Conflict, (await DeactivateAsync(owner, transfers)).StatusCode);
        transfers[second.CompanyId] = first.Id;
        Assert.Equal(HttpStatusCode.Conflict, (await DeactivateAsync(owner, transfers)).StatusCode);
        Assert.Equal("recruiter", await fixture.QueryAsync("SELECT role FROM portal.company_members WHERE id = $1", first.Id));
        Assert.Equal(2, (await owner.GetFromJsonAsync<CompanyMembershipResponse[]>("/api/companies"))!.Length);

        transfers[second.CompanyId] = second.Id;
        Assert.Equal(HttpStatusCode.BadRequest, (await DeactivateAsync(owner, transfers, "Incorrect-123!")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await DeactivateAsync(owner, transfers)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await owner.GetAsync("/api/account")).StatusCode);
        foreach (var firm in firms)
        {
            var successor = Assert.Single((await next.GetFromJsonAsync<CompanyMemberResponse[]>(MembersPath(firm)))!);
            Assert.Equal(CompanyMemberRoles.Owner, successor.Role);
            Assert.Equal(email, successor.Email);
        }
        Assert.Equal("published", await fixture.QueryAsync("SELECT status FROM portal.job_offers WHERE id = $1", jobId!));
    }

    [Fact]
    public async Task ConcurrentOwnersCannotBothDeactivate()
    {
        using var owner = fixture.CreateClient();
        var company = await RegisterCompanyAsync(owner);
        using var other = fixture.CreateClient();
        var member = await AddAsync(owner, MembersPath(company), (await RegisterAsync(other)).Email);
        await fixture.QueryAsync("UPDATE portal.company_members SET role = 'owner' WHERE id = $1", member.Id);

        var responses = await Task.WhenAll(DeactivateAsync(owner), DeactivateAsync(other));
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.NoContent);
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
        var remaining = responses[0].StatusCode == HttpStatusCode.Conflict ? owner : other;
        Assert.Equal(CompanyMemberRoles.Owner,
            Assert.Single((await remaining.GetFromJsonAsync<CompanyMemberResponse[]>(MembersPath(company)))!).Role);
    }

    [Fact]
    public async Task SimultaneousTransferAndSuccessorDeactivationLeaveOneActiveOwner()
    {
        using var owner = fixture.CreateClient();
        var company = await RegisterCompanyAsync(owner);
        using var successor = fixture.CreateClient();
        var member = await AddAsync(owner, MembersPath(company), (await RegisterAsync(successor)).Email);

        var responses = await Task.WhenAll(
            DeactivateAsync(owner, new() { [company.Company.Id] = member.Id }), DeactivateAsync(successor));
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.NoContent);
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
        var remaining = responses[0].StatusCode == HttpStatusCode.Conflict ? owner : successor;
        Assert.Equal(CompanyMemberRoles.Owner,
            Assert.Single((await remaining.GetFromJsonAsync<CompanyMemberResponse[]>(MembersPath(company)))!).Role);
    }

    private static Task<HttpResponseMessage> DeactivateAsync(HttpClient client,
        Dictionary<Guid, Guid>? transfers = null, string password = "Valid-password-123") =>
        client.PostAsJsonAsync("/api/account/deactivate", new DeactivateAccountRequest
        {
            CurrentPassword = password,
            OwnershipTransfers = transfers ?? []
        });

    private static string MembersPath(CompanyMembershipResponse company) => $"/api/companies/{company.Company.Id}/members";

    private static async Task AssertManagementDeniedAsync(
        HttpClient client, string path, CompanyMemberResponse member, HttpStatusCode status)
    {
        Assert.Equal(status, (await client.PostAsJsonAsync(path,
            new AddCompanyMemberRequest { Email = member.Email })).StatusCode);
        Assert.Equal(status, (await client.PatchAsJsonAsync($"{path}/{member.Id}",
            new UpdateCompanyMemberRequest { Role = CompanyMemberRoles.Admin })).StatusCode);
        Assert.Equal(status, (await client.DeleteAsync($"{path}/{member.Id}")).StatusCode);
    }

    private static async Task<CompanyMembershipResponse> RegisterCompanyAsync(HttpClient client)
    {
        await RegisterAsync(client);
        return await CreateCompanyAsync(client);
    }

    private static async Task<UserResponse> RegisterAsync(HttpClient client, string role = UserRoles.Company)
    {
        var response = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest
        {
            Email = $"{Guid.NewGuid():N}@example.com",
            Password = "Valid-password-123",
            ConfirmPassword = "Valid-password-123",
            FirstName = "Test",
            LastName = "User",
            Role = role
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var auth = (await response.Content.ReadFromJsonAsync<AuthResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return auth.User;
    }

    private static async Task<CompanyMembershipResponse> CreateCompanyAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync("/api/companies", new CreateCompanyRequest
        {
            Name = "Test company",
            CountryCode = "CZ"
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CompanyMembershipResponse>())!;
    }

    private static async Task<CompanyMemberResponse> AddAsync(
        HttpClient client, string path, string email, string role = CompanyMemberRoles.Recruiter)
    {
        var response = await client.PostAsJsonAsync(path, new AddCompanyMemberRequest { Email = email, Role = role });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CompanyMemberResponse>())!;
    }
}
