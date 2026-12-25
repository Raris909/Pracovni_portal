using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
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
using Portal.Api.Notifications;
using Portal.Api.Profiles;
using Portal.Api.Profiles.Storage;
using Portal.Api.Recruitment;
using Portal.Contracts.Auth;

var builder = WebApplication.CreateBuilder(args);

builder.ConfigureDevelopmentEnvironment(args);

builder.Services
    .AddPortalCore()
    .AddPortalDatabase()
    .AddPortalDomainServices()
    .AddPortalDocumentStorage()
    .AddPortalAi()
    .AddPortalAuth()
    .AddPortalRateLimiting()
    .AddPortalRealtimeAndHealth();

if (builder.Environment.IsDevelopment())
{
    builder.Services
        .AddPortalDevelopmentCors()
        .AddPortalSwagger();
}

var app = builder.Build();

app.UsePortalMiddleware()
   .MapPortalEndpoints();

app.Run();

public partial class Program;

file static class PortalStartupExtensions
{
    private const string AuthRateLimitPolicy = "auth";
    private const string AiCvReviewRateLimitPolicy = "ai-cv-review";

    public static WebApplicationBuilder ConfigureDevelopmentEnvironment(
        this WebApplicationBuilder builder,
        string[] args)
    {
        if (builder.Environment.IsDevelopment())
        {
            var envPath = Path.GetFullPath("../../.env", builder.Environment.ContentRootPath);
            builder.Configuration
                .AddDotNetEnv(envPath, LoadOptions.NoEnvVars())
                .AddEnvironmentVariables()
                .AddCommandLine(args);
        }

        return builder;
    }

    public static IServiceCollection AddPortalCore(this IServiceCollection services)
    {
        services.AddControllers();
        services.AddProblemDetails();
        services.AddSingleton(TimeProvider.System);

        return services;
    }

    public static IServiceCollection AddPortalDatabase(this IServiceCollection services)
    {
        services.AddSingleton(sp =>
        {
            var configuration = sp.GetRequiredService<IConfiguration>();
            var connectionString = configuration.GetConnectionString("Portal")
                ?? throw new InvalidOperationException("ConnectionStrings:Portal must be configured.");

            return NpgsqlDataSource.Create(connectionString);
        });

        return services;
    }

    public static IServiceCollection AddPortalDomainServices(this IServiceCollection services)
    {
        services.AddScoped<IPasswordHasher<UserResponse>, PasswordHasher<UserResponse>>();
        services.AddScoped<TokenService>();
        services.AddScoped<AccessTokenRepository>();
        services.AddScoped<INotificationRepository, NotificationRepository>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<AuthService>();

        services.AddScoped<ICompanyRepository, CompanyRepository>();
        services.AddScoped<CompanyMembershipService>();
        services.AddScoped<IJobOfferRepository, JobOfferRepository>();

        services.AddScoped<ICandidateProfileRepository, CandidateProfileRepository>();
        services.AddScoped<ICandidateDocumentRepository, CandidateDocumentRepository>();
        services.AddScoped<CandidateCvService>();

        services.AddScoped<IApplicationSubmissionService, ApplicationSubmissionService>();
        services.AddScoped<ICandidateApplicationRepository, CandidateApplicationRepository>();
        services.AddScoped<ICompanyApplicationRepository, CompanyApplicationRepository>();
        services.AddScoped<IRecruitmentStageRepository, RecruitmentStageRepository>();
        services.AddScoped<IApplicationStageRepository, ApplicationStageRepository>();
        services.AddScoped<ICandidateEvaluationRepository, CandidateEvaluationRepository>();
        services.AddScoped<IInterviewSlotRepository, InterviewSlotRepository>();
        services.AddScoped<IInterviewBookingRepository, InterviewBookingRepository>();

        services.AddScoped<IChatRepository, ChatRepository>();
        services.AddScoped<ChatMessageDelivery>();
        services.AddSingleton<SessionConnections>();

        return services;
    }

    public static IServiceCollection AddPortalDocumentStorage(this IServiceCollection services)
    {
        services.AddOptions<DocumentStorageOptions>()
            .BindConfiguration(DocumentStorageOptions.SectionName);
        services.AddSingleton<IDocumentStorage, LocalFileSystemDocumentStorage>();

        return services;
    }

    public static IServiceCollection AddPortalAi(this IServiceCollection services)
    {
        services.AddScoped<ICvReviewRepository, CvReviewRepository>();

        services.AddOptions<GeminiOptions>()
            .BindConfiguration(GeminiOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddHttpClient<ICvAnalysisClient, GeminiCvAnalysisClient>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(45);
        });

        return services;
    }

    public static IServiceCollection AddPortalAuth(this IServiceCollection services)
    {
        services.AddOptions<JwtOptions>()
            .BindConfiguration("Jwt")
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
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
                        if ((context.Request.Path.StartsWithSegments("/hubs/chat")
                             || context.Request.Path.StartsWithSegments("/hubs/notifications"))
                            && context.Request.Query.TryGetValue("access_token", out var accessToken))
                        {
                            context.Token = accessToken;
                        }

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

        services.AddAuthorization(options =>
        {
            options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
            options.AddPolicy(UserRoles.Candidate, policy => policy.RequireRole(UserRoles.Candidate));
            options.AddPolicy(UserRoles.Company, policy => policy.RequireRole(UserRoles.Company));
        });

        return services;
    }

    public static IServiceCollection AddPortalRateLimiting(this IServiceCollection services)
    {
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            options.OnRejected = async (context, cancellationToken) =>
            {
                var response = context.HttpContext.Response;
                response.StatusCode = StatusCodes.Status429TooManyRequests;
                response.ContentType = "application/problem+json";

                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    response.Headers.RetryAfter = Math.Ceiling(retryAfter.TotalSeconds)
                        .ToString(CultureInfo.InvariantCulture);
                }

                var isAiReviewEndpoint = context.HttpContext.Request.Path.Value?
                    .Contains("/cv-reviews", StringComparison.OrdinalIgnoreCase) == true;
                var errorMessage = isAiReviewEndpoint
                    ? "Příliš mnoho požadavků na AI analýzu. Zkuste to prosím za chvíli."
                    : "Příliš mnoho požadavků. Zkuste to prosím za chvíli.";

                await response.WriteAsJsonAsync(new
                {
                    title = errorMessage,
                    message = errorMessage,
                    status = StatusCodes.Status429TooManyRequests
                }, cancellationToken);
            };

            options.AddPolicy(AuthRateLimitPolicy, httpContext =>
            {
                // Read per request so tests (and deployments) can override the limit through configuration.
                var permitLimit = httpContext.RequestServices.GetRequiredService<IConfiguration>()
                    .GetValue<int?>("RateLimiting:AuthPermitLimit") ?? 10;

                // Behind Caddy the real client address arrives in X-Forwarded-For (Caddy overwrites any value sent by the client).
                var forwarded = httpContext.Request.Headers["X-Forwarded-For"].ToString().Split(',')[0].Trim();
                var key = !string.IsNullOrEmpty(forwarded)
                    ? forwarded
                    : httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

                return RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: key,
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = permitLimit,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                        AutoReplenishment = true
                    });
            });

            options.AddPolicy(AiCvReviewRateLimitPolicy, httpContext =>
            {
                var partitionKey = httpContext.User.FindFirstValue(JwtRegisteredClaimNames.Sub)
                    ?? httpContext.Connection.RemoteIpAddress?.ToString()
                    ?? "anonymous";

                return RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: partitionKey,
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 10,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                        AutoReplenishment = true
                    });
            });
        });

        return services;
    }

    public static IServiceCollection AddPortalRealtimeAndHealth(this IServiceCollection services)
    {
        services.AddSignalR();
        services.AddHostedService<NotificationListener>();
        services.AddHostedService<InterviewReminderService>();
        services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database", tags: ["ready"]);

        return services;
    }

    public static IServiceCollection AddPortalDevelopmentCors(this IServiceCollection services)
    {
        services.AddCors(options => options.AddDefaultPolicy(policy =>
            policy.WithOrigins("http://localhost:5180").AllowAnyHeader().AllowAnyMethod()));

        return services;
    }

    public static IServiceCollection AddPortalSwagger(this IServiceCollection services)
    {
        services.AddEndpointsApiExplorer();
        services.AddSwaggerGen(options =>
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

        return services;
    }

    public static WebApplication UsePortalMiddleware(this WebApplication app)
    {
        app.UseExceptionHandler();

        if (app.Environment.IsDevelopment())
        {
            app.UseSwagger();
            app.UseSwaggerUI(c =>
            {
                c.SwaggerEndpoint("/swagger/v1/swagger.json", "Portal API v1");
            });
            app.UseCors();
        }

        app.UseAuthentication();
        app.UseAuthorization();
        app.UseRateLimiter();

        return app;
    }

    public static WebApplication MapPortalEndpoints(this WebApplication app)
    {
        app.MapControllers();
        app.MapHub<ChatHub>("/hubs/chat", options => options.CloseOnAuthenticationExpiration = true);
        app.MapHub<NotificationHub>("/hubs/notifications", options => options.CloseOnAuthenticationExpiration = true);
        app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
        app.MapHealthChecks("/health/ready", new HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains("ready")
        }).AllowAnonymous();

        return app;
    }
}
