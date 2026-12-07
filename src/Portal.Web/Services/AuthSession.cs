using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Portal.Contracts.Auth;

namespace Portal.Web.Services;

public sealed class AuthSession(HttpClient http)
{
    public UserResponse? User { get; private set; }
    public string? AccessToken { get; private set; }
    public event Action? Changed;

    public async Task<string?> RegisterAsync(RegisterRequest request) =>
        await CompleteLoginAsync(await http.PostAsJsonAsync("api/auth/register", request));

    public async Task<string?> LoginAsync(LoginRequest request) =>
        await CompleteLoginAsync(await http.PostAsJsonAsync("api/auth/login", request));

    public async Task<bool> LogoutAsync()
    {
        var token = AccessToken;
        if (token is null)
            return true;

        try
        {
            using var response = await http.PostAsync("api/auth/logout", null);
            return response.IsSuccessStatusCode || response.StatusCode == HttpStatusCode.Unauthorized;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            return false;
        }
        finally
        {
            if (AccessToken == token)
                Logout();
        }
    }

    public void UpdateUser(UserResponse updatedUser)
    {
        if (User is null)
            return;

        User = updatedUser;
        Changed?.Invoke();
    }

    public void UpdateUserName(string firstName, string lastName)
    {
        if (User is null)
            return;

        User = User with
        {
            FirstName = firstName,
            LastName = lastName
        };
        Changed?.Invoke();
    }

    public void Logout()
    {
        User = null;
        AccessToken = null;
        http.DefaultRequestHeaders.Authorization = null;
        Changed?.Invoke();
    }

    private async Task<string?> CompleteLoginAsync(HttpResponseMessage response)
    {
        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                return response.StatusCode switch
                {
                    HttpStatusCode.Conflict => "E-mail je již registrován.",
                    HttpStatusCode.Unauthorized => "Nesprávný e-mail nebo heslo.",
                    HttpStatusCode.BadRequest => "Zkontrolujte vyplněné údaje.",
                    _ => "Přihlášení se nezdařilo. Zkuste to později."
                };
            }

            var auth = (await response.Content.ReadFromJsonAsync<AuthResponse>())!;
            User = auth.User;
            AccessToken = auth.AccessToken;
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
            Changed?.Invoke();
            return null;
        }
    }
}
