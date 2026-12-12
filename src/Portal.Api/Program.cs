using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using DotNetEnv;
using DotNetEnv.Configuration;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Npgsql;
using Portal.Api.Ai;
using Portal.Api.Applications;
using Portal.Api.Auth;
using Portal.Api.Chat;
using Portal.Api.Companies;
using Portal.Api.CvReviews;
using Portal.Api.Health;
using Portal.Api.Jobs;
using Portal.Api.Profiles;
using Portal.Api.Recruitment;
using Portal.Api.Profiles.Storage;
using Portal.Contracts.Auth;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

if (builder.Environment.IsDevelopment())
{
    var envPath = Path.GetFullPath("../../.env", builder.Environment.ContentRootPath);
    builder.Configuration.AddDotNetEnv(envPath, LoadOptions.NoEnvVars())
        .AddEnvironmentVariables()
        .AddCommandLine(args);
}

builder.Services.AddControllers();
builder.Services.AddProblemDetails();

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        options.AddPolicy("auth", httpContext =>
    {
        // Read per request so tests (and deployments) can override the limit through configuration.
        var permitLimit = httpContext.RequestServices.GetRequiredService<IConfiguration>()
            .GetValue<int?>("RateLimiting:AuthPermitLimit") ?? 10;

        // Behind Caddy the real client address arrives in X-Forwarded-For (Caddy overwrites any value sent by the client).
        var forwarded = httpContext.Request.Headers["X-Forwarded-For"].ToString().Split(',')[0].Trim();
        var key = !string.IsNullOrEmpty(forwarded)
            ? forwarded
            : httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permitLimit,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        });
    });
});

builder.Services.AddOptions<JwtOptions>().BindConfiguration("Jwt")
    .ValidateDataAnnotations().ValidateOnStart();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(
    builder.Configuration.GetConnectionString("Portal")
    ?? throw new InvalidOperationException("ConnectionStrings:Portal must be configured.")));
builder.Services.AddScoped<IPasswordHasher<UserResponse>, PasswordHasher<UserResponse>>();
builder.Services.AddScoped<TokenService>();
builder.Services.AddScoped<AccessTokenRepository>();
builder.Services.AddScoped<IUserRepository, UserRepository>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<ICompanyRepository, CompanyRepository>();
builder.Services.AddScoped<CompanyMembershipService>();
builder.Services.AddScoped<IJobOfferRepository, JobOfferRepository>();
builder.Services.AddScoped<ICandidateProfileRepository, CandidateProfileRepository>();

builder.Services.AddScoped<IChatRepository, ChatRepository>();
builder.Services.AddScoped<ChatMessageDelivery>();
builder.Services.AddSingleton<ChatConnections>();

builder.Services.AddScoped<ICvReviewRepository, CvReviewRepository>();
builder.Services.AddScoped<IRecruitmentStageRepository, RecruitmentStageRepository>();
builder.Services.AddScoped<IApplicationStageRepository, ApplicationStageRepository>();
builder.Services.AddScoped<ICandidateEvaluationRepository, CandidateEvaluationRepository>();
builder.Services.AddScoped<IInterviewSlotRepository, InterviewSlotRepository>();
builder.Services.AddScoped<IInterviewBookingRepository, InterviewBookingRepository>();

builder.Services.AddScoped<IApplicationSubmissionService, ApplicationSubmissionService>();
builder.Services.AddScoped<ICandidateApplicationRepository, CandidateApplicationRepository>();
builder.Services.Configure<GeminiOptions>(builder.Configuration.GetSection(GeminiOptions.SectionName));
builder.Services.AddHttpClient<ICvAnalysisClient, GeminiCvAnalysisClient>();

builder.Services.AddScoped<ICompanyApplicationRepository, CompanyApplicationRepository>();

builder.Services.Configure<DocumentStorageOptions>(
    builder.Configuration.GetSection(DocumentStorageOptions.SectionName));
builder.Services.AddSingleton<IDocumentStorage, LocalFileSystemDocumentStorage>();
builder.Services.AddScoped<ICandidateDocumentRepository, CandidateDocumentRepository>();
builder.Services.AddScoped<CandidateCvService>();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<IOptions<JwtOptions>>((options, jwtOptions) =>
    {
        var jwt = jwtOptions.Value;
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = jwt.Issuer,
            ValidAudience = jwt.Audience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)),
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            NameClaimType = "sub",
            RoleClaimType = "role",
            ClockSkew = JwtOptions.ClockSkew
        };
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                if (context.Request.Path.StartsWithSegments("/hubs/chat")
                    && context.Request.Query.TryGetValue("access_token", out var accessToken))
                    context.Token = accessToken;
                return Task.CompletedTask;
            },
            OnTokenValidated = async context =>
            {
                var tokens = context.HttpContext.RequestServices.GetRequiredService<AccessTokenRepository>();
                if (!Guid.TryParse(context.Principal?.FindFirstValue(JwtRegisteredClaimNames.Sub), out var userId)
                    || !Guid.TryParse(context.Principal?.FindFirstValue(JwtRegisteredClaimNames.Jti), out var tokenId)
                    || !await tokens.IsAllowedAsync(userId, tokenId, context.HttpContext.RequestAborted))
                {
                    context.Fail("The access token is no longer authorized.");
                }
            }
        };
    });

builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
    options.AddPolicy(UserRoles.Candidate, policy => policy.RequireRole(UserRoles.Candidate));
    options.AddPolicy(UserRoles.Company, policy => policy.RequireRole(UserRoles.Company));
});

builder.Services.AddSignalR();
builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database", tags: ["ready"]);

if (builder.Environment.IsDevelopment())
{
    builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
        policy.WithOrigins("http://localhost:5180").AllowAnyHeader().AllowAnyMethod()));
}

// Swashbuckle Swagger Configuration
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo { Title = "Portal API", Version = "v1" });

    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "Bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Enter your valid JWT token."
    });

    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            Array.Empty<string>()
        }
    });
});

var app = builder.Build();

app.UseSwagger();
app.UseSwaggerUI(c =>
{
    c.SwaggerEndpoint("/swagger/v1/swagger.json", "Portal API v1");
});

app.UseExceptionHandler();
if (app.Environment.IsDevelopment())
    app.UseCors();

app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapHub<ChatHub>("/hubs/chat", options => options.CloseOnAuthenticationExpiration = true);
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") }).AllowAnonymous();

app.Run();

public partial class Program;
