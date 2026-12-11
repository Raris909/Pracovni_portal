using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Portal.Contracts.Auth;

namespace Portal.IntegrationTests;

public sealed class AccountTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task UpdateAccount_PersistsNameAndPhoneForCompanyUser()
    {
        using var client = fixture.CreateClient();
        var auth = await RegisterAndAuthenticateAsync(client, UserRoles.Company, "AccountPass123!");

        var updateResponse = await client.PutAsJsonAsync(
            "/api/account",
            new UpdateAccountRequest
            {
                FirstName = "  Tereza  ",
                LastName = "  Králová  ",
                Phone = " +420601112233 "
            });

        Assert.Equal(HttpStatusCode.OK, updateResponse.StatusCode);
        var updated = await updateResponse.Content.ReadFromJsonAsync<UserResponse>();
        Assert.NotNull(updated);
        Assert.Equal(auth.User.Id, updated!.Id);
        Assert.Equal("Tereza", updated.FirstName);
        Assert.Equal("Králová", updated.LastName);
        Assert.Equal("+420601112233", updated.Phone);

        var fetchedAccount = await client.GetFromJsonAsync<UserResponse>("/api/account");
        var fetchedMe = await client.GetFromJsonAsync<UserResponse>("/api/auth/me");
        Assert.Equal(updated, fetchedAccount);
        Assert.Equal(updated, fetchedMe);
    }

    [Fact]
    public async Task ChangePassword_ReplacesPasswordAndRejectsWrongCurrentPassword()
    {
        using var client = fixture.CreateClient();
        var auth = await RegisterAndAuthenticateAsync(client, UserRoles.Candidate, "InitialPass123!");

        var wrongCurrent = await client.PutAsJsonAsync(
            "/api/account/password",
            new ChangePasswordRequest
            {
                CurrentPassword = "WrongPass123!",
                NewPassword = "UpdatedPass456!"
            });
        Assert.Equal(HttpStatusCode.BadRequest, wrongCurrent.StatusCode);

        var changeResponse = await client.PutAsJsonAsync(
            "/api/account/password",
            new ChangePasswordRequest
            {
                CurrentPassword = "InitialPass123!",
                NewPassword = "UpdatedPass456!"
            });
        Assert.Equal(HttpStatusCode.NoContent, changeResponse.StatusCode);

        var oldLogin = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest { Email = auth.User.Email, Password = "InitialPass123!" });
        Assert.Equal(HttpStatusCode.Unauthorized, oldLogin.StatusCode);

        var newLogin = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest { Email = auth.User.Email, Password = "UpdatedPass456!" });
        Assert.Equal(HttpStatusCode.OK, newLogin.StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ChangePassword_WithConcurrentLoginRehash_KeepsTheNewPassword(bool pauseLogin)
    {
        const string oldPassword = "InitialPass123!";
        const string newPassword = "UpdatedPass456!";
        using var client = fixture.CreateClient();
        var auth = await RegisterAndAuthenticateAsync(client, UserRoles.Candidate, oldPassword);
        var legacyHasher = new PasswordHasher<UserResponse>(Options.Create(new PasswordHasherOptions
        {
            CompatibilityMode = PasswordHasherCompatibilityMode.IdentityV2
        }));
        await fixture.QueryAsync("UPDATE portal.users SET password_hash = $1 WHERE id = $2",
            legacyHasher.HashPassword(auth.User, oldPassword), auth.User.Id);

        var pausingHasher = new PausingPasswordHasher(pauseLogin ? oldPassword : newPassword);
        using var pausedFactory = fixture.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<IPasswordHasher<UserResponse>>(pausingHasher)));
        using var pausedClient = pausedFactory.CreateClient();
        pausedClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);

        var login = new LoginRequest { Email = auth.User.Email, Password = oldPassword };
        var change = new ChangePasswordRequest { CurrentPassword = oldPassword, NewPassword = newPassword };
        var pausedOperation = pauseLogin
            ? pausedClient.PostAsJsonAsync("/api/auth/login", login)
            : pausedClient.PutAsJsonAsync("/api/account/password", change);

        try
        {
            await pausingHasher.HashingStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            using var completed = pauseLogin
                ? await client.PutAsJsonAsync("/api/account/password", change)
                : await client.PostAsJsonAsync("/api/auth/login", login);
            Assert.Equal(pauseLogin ? HttpStatusCode.NoContent : HttpStatusCode.OK, completed.StatusCode);
        }
        finally
        {
            pausingHasher.ResumeHashing.TrySetResult();
        }

        using var resumed = await pausedOperation;
        using var oldLogin = await client.PostAsJsonAsync("/api/auth/login", login);
        using var newLogin = await client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest { Email = auth.User.Email, Password = newPassword });
        Assert.Equal(HttpStatusCode.OK, newLogin.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, oldLogin.StatusCode);
        Assert.Equal(pauseLogin ? HttpStatusCode.Unauthorized : HttpStatusCode.NoContent, resumed.StatusCode);
    }

    [Fact]
    public async Task DeactivateAccount_DisablesAccountAndBlocksSubsequentAccess()
    {
        using var client = fixture.CreateClient();
        var auth = await RegisterAndAuthenticateAsync(client, UserRoles.Company, "DeactivatePass1!");

        var wrongPassword = await client.PostAsJsonAsync(
            "/api/account/deactivate",
            new DeactivateAccountRequest { CurrentPassword = "WrongPass123!" });
        Assert.Equal(HttpStatusCode.BadRequest, wrongPassword.StatusCode);

        var deactivateResponse = await client.PostAsJsonAsync(
            "/api/account/deactivate",
            new DeactivateAccountRequest { CurrentPassword = "DeactivatePass1!" });
        Assert.Equal(HttpStatusCode.NoContent, deactivateResponse.StatusCode);

        var isActive = await fixture.QueryAsync(
            "SELECT is_active FROM portal.users WHERE id = $1",
            auth.User.Id);
        Assert.Equal(false, isActive);

        var getAccountResponse = await client.GetAsync("/api/account");
        Assert.Equal(HttpStatusCode.Unauthorized, getAccountResponse.StatusCode);

        var getMeResponse = await client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, getMeResponse.StatusCode);

        var loginResponse = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest { Email = auth.User.Email, Password = "DeactivatePass1!" });
        Assert.Equal(HttpStatusCode.Unauthorized, loginResponse.StatusCode);
    }

    [Fact]
    public async Task DeactivatedCandidateCannotUseIssuedTokenToAccessApplicationsOrCv()
    {
        const string password = "DeactivatePass1!";
        using var client = fixture.CreateClient();
        await RegisterAndAuthenticateAsync(client, UserRoles.Candidate, password);

        using var deactivate = await client.PostAsJsonAsync(
            "/api/account/deactivate", new DeactivateAccountRequest { CurrentPassword = password });
        Assert.Equal(HttpStatusCode.NoContent, deactivate.StatusCode);

        foreach (var path in new[] { "/api/applications", "/api/profile/cv/history", "/api/profile/cv/reviews", "/api/chat/conversations" })
        {
            using var response = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        using var review = await client.PostAsync("/api/profile/cv/reviews", null);
        Assert.Equal(HttpStatusCode.Unauthorized, review.StatusCode);

        using var jobs = await client.GetAsync("/api/jobs");
        Assert.Equal(HttpStatusCode.OK, jobs.StatusCode);
    }

    private static async Task<AuthResponse> RegisterAndAuthenticateAsync(
        HttpClient client, string role, string password)
    {
        var email = $"account-{Guid.NewGuid():N}@example.com";
        var response = await client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest
            {
                Email = email,
                Password = password,
                ConfirmPassword = password,
                FirstName = "Jan",
                LastName = "Novák",
                Role = role
            });
        response.EnsureSuccessStatusCode();

        var auth = (await response.Content.ReadFromJsonAsync<AuthResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return auth;
    }

    private sealed class PausingPasswordHasher(string pausedPassword) : PasswordHasher<UserResponse>
    {
        public TaskCompletionSource HashingStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ResumeHashing { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override string HashPassword(UserResponse user, string password)
        {
            if (password == pausedPassword)
            {
                HashingStarted.TrySetResult();
                ResumeHashing.Task.WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
            }

            return base.HashPassword(user, password);
        }
    }
}
