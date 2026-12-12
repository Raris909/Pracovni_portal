using System.IO.Compression;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Microsoft.Playwright;

namespace Portal.E2E.Tests;

internal sealed class PortalApiSeeder : IDisposable
{
    private readonly HttpClient _http;

    public PortalApiSeeder(string webBaseUrl)
    {
        var envApiUrl = Environment.GetEnvironmentVariable("PORTAL_E2E_API_URL");
        var apiBaseUrl = !string.IsNullOrWhiteSpace(envApiUrl)
            ? envApiUrl.TrimEnd('/')
            : webBaseUrl.Contains(":5180", StringComparison.OrdinalIgnoreCase)
                ? webBaseUrl.Replace(":5180", ":5080", StringComparison.OrdinalIgnoreCase)
                : webBaseUrl;

        var handler = new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
        };

        _http = new HttpClient(handler)
        {
            BaseAddress = new Uri(apiBaseUrl + "/")
        };
    }

    public async Task<SeededAuth> RegisterAsync(
        string email,
        string firstName,
        string lastName,
        string role,
        string password = PortalUiHelpers.StrongPassword)
    {
        using var response = await _http.PostAsJsonAsync("api/auth/register", new
        {
            email,
            password,
            confirmPassword = password,
            firstName,
            lastName,
            role
        });

        await EnsureSuccessAsync(response, "Register");
        return (await response.Content.ReadFromJsonAsync<SeededAuth>())!;
    }

    public async Task<SeededCompanyMembership> CreateCompanyAsync(
        string accessToken,
        string name,
        string? registrationNumber = null,
        string countryCode = "CZ")
    {
        using var request = CreateAuthorizedRequest(HttpMethod.Post, "api/companies", accessToken);
        request.Content = JsonContent.Create(new
        {
            name,
            registrationNumber,
            countryCode,
            description = "Seedovaná testovací firma pro E2E testy.",
            websiteUrl = "https://e2e-company.example.cz",
            address = "Praha 1"
        });

        using var response = await _http.SendAsync(request);
        await EnsureSuccessAsync(response, "CreateCompany");
        return (await response.Content.ReadFromJsonAsync<SeededCompanyMembership>())!;
    }

    public async Task<SeededMember> AddCompanyMemberAsync(
        string ownerToken,
        Guid companyId,
        string email,
        string role = "recruiter")
    {
        using var request = CreateAuthorizedRequest(HttpMethod.Post, $"api/companies/{companyId}/members", ownerToken);
        request.Content = JsonContent.Create(new { email, role });

        using var response = await _http.SendAsync(request);
        await EnsureSuccessAsync(response, "AddCompanyMember");
        return (await response.Content.ReadFromJsonAsync<SeededMember>())!;
    }

    public async Task<SeededJob> CreateJobAsync(
        string accessToken,
        Guid companyId,
        string title,
        string description = "Popis testovací pozice",
        string requirements = "C#, PostgreSQL",
        string? location = "Praha",
        string workMode = "hybrid",
        string employmentType = "full_time",
        decimal? salaryMin = null,
        decimal? salaryMax = null,
        string? salaryCurrency = null,
        string? salaryPeriod = null,
        DateTimeOffset? applicationDeadline = null,
        bool publish = false)
    {
        using var createReq = CreateAuthorizedRequest(HttpMethod.Post, $"api/companies/{companyId}/jobs", accessToken);
        createReq.Content = JsonContent.Create(new
        {
            title,
            description,
            requirements,
            location,
            workMode,
            employmentType,
            salaryMin,
            salaryMax,
            salaryCurrency,
            salaryPeriod,
            applicationDeadline
        });

        using var createResp = await _http.SendAsync(createReq);
        await EnsureSuccessAsync(createResp, "CreateJob");
        var job = (await createResp.Content.ReadFromJsonAsync<SeededJob>())!;

        if (!publish)
            return job;

        using var publishReq = CreateAuthorizedRequest(
            HttpMethod.Post, $"api/companies/{companyId}/jobs/{job.Id}/publish", accessToken);
        using var publishResp = await _http.SendAsync(publishReq);
        await EnsureSuccessAsync(publishResp, "PublishJob");
        return (await publishResp.Content.ReadFromJsonAsync<SeededJob>())!;
    }

    public async Task CloseJobsSafelyAsync(string accessToken, Guid companyId, IEnumerable<Guid> jobIds)
    {
        foreach (var jobId in jobIds)
        {
            try
            {
                using var req = CreateAuthorizedRequest(
                    HttpMethod.Post, $"api/companies/{companyId}/jobs/{jobId}/close", accessToken);
                using var _ = await _http.SendAsync(req);
            }
            catch
            {
                // Ignorujeme chyby při úklidu, aby nezkreslily výsledek testu
            }
        }
    }

    public async Task<SeededStage> CreateStageAsync(
        string accessToken,
        Guid companyId,
        Guid jobId,
        string name,
        string kind,
        int position,
        string? description = null)
    {
        using var req = CreateAuthorizedRequest(
            HttpMethod.Post, $"api/companies/{companyId}/jobs/{jobId}/stages", accessToken);
        req.Content = JsonContent.Create(new { name, kind, position, description });

        using var resp = await _http.SendAsync(req);
        await EnsureSuccessAsync(resp, "CreateStage");
        return (await resp.Content.ReadFromJsonAsync<SeededStage>())!;
    }

    public async Task<SeededDocument> UploadPdfCvAsync(
        string candidateToken,
        string fileName,
        string text = "E2E Seeded Candidate CV",
        bool setAsCurrent = true)
    {
        using var form = new MultipartFormDataContent();
        var bytes = Encoding.UTF8.GetBytes($"%PDF-1.7\n% E2E\n{text}\n%%EOF");
        var fileContent = new ByteArrayContent(bytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(fileContent, "file", fileName);

        using var req = CreateAuthorizedRequest(
            HttpMethod.Post,
            $"api/profile/cv?setAsCurrent={setAsCurrent.ToString().ToLowerInvariant()}",
            candidateToken);
        req.Content = form;

        using var resp = await _http.SendAsync(req);
        await EnsureSuccessAsync(resp, "UploadPdfCv");
        return (await resp.Content.ReadFromJsonAsync<SeededDocument>())!;
    }

    public async Task<SeededApplication> SubmitApplicationAsync(
        string candidateToken,
        Guid jobOfferId,
        string? coverMessage = "Zájem o pozici.",
        IReadOnlyList<Guid>? documentIds = null)
    {
        using var req = CreateAuthorizedRequest(
            HttpMethod.Post, $"api/jobs/{jobOfferId}/applications", candidateToken);
        req.Content = JsonContent.Create(new { coverMessage, documentIds });

        using var resp = await _http.SendAsync(req);
        await EnsureSuccessAsync(resp, "SubmitApplication");
        return (await resp.Content.ReadFromJsonAsync<SeededApplication>())!;
    }

    public static FilePayload CreateValidDocxPayload(string fileName, string text = "Jan Novak - Senior .NET Engineer")
    {
        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = archive.CreateEntry("word/document.xml");
            using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
            writer.Write($"""
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
                  <w:body>
                    <w:p><w:r><w:t>{text}</w:t></w:r></w:p>
                  </w:body>
                </w:document>
                """);
        }

        return new FilePayload
        {
            Name = fileName,
            MimeType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            Buffer = ms.ToArray()
        };
    }

    private static HttpRequestMessage CreateAuthorizedRequest(HttpMethod method, string relativeUrl, string token)
    {
        var req = new HttpRequestMessage(method, relativeUrl);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return req;
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, string operation)
    {
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync();
            throw new HttpRequestException($"{operation} failed ({(int)response.StatusCode}): {body}");
        }
    }

    public void Dispose() => _http.Dispose();

    public sealed record SeededUser(Guid Id, string Email, string FirstName, string LastName, string Role);
    public sealed record SeededAuth(string AccessToken, SeededUser User);
    public sealed record SeededCompany(Guid Id, string Name);
    public sealed record SeededMember(Guid Id, Guid CompanyId, Guid UserId, string Email, string FirstName, string LastName, string Role);
    public sealed record SeededCompanyMembership(SeededCompany Company, SeededMember Membership);
    public sealed record SeededJob(Guid Id, Guid CompanyId, string Title, string Status);
    public sealed record SeededStage(Guid Id, Guid JobOfferId, string Name, string Kind, int Position);
    public sealed record SeededDocument(Guid Id, string OriginalFilename, bool IsCurrentCv);
    public sealed record SeededApplication(Guid Id, Guid JobOfferId, string Status);
}
