using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Portal.Api.Ai;
using Portal.Api.Profiles;
using Portal.Api.Profiles.Storage;
using Portal.Contracts.Auth;
using Portal.Contracts.CvReviews;
using Portal.Contracts.Profiles;

namespace Portal.Api.CvReviews;

[ApiController]
[Authorize(Policy = UserRoles.Candidate)]
[Route("api/profiles/me/cv-reviews")]
[Route("api/profile/cv/reviews")]
public sealed class CandidateCvReviewsController : ControllerBase
{
    private readonly ICvReviewRepository _reviewRepo;
    private readonly ICandidateDocumentRepository _docRepo;
    private readonly IDocumentStorage _storage;
    private readonly ICvAnalysisClient _aiClient;
    private readonly GeminiOptions _geminiOptions;
    private readonly ILogger<CandidateCvReviewsController> _logger;

    public CandidateCvReviewsController(
        ICvReviewRepository reviewRepo,
        ICandidateDocumentRepository docRepo,
        IDocumentStorage storage,
        ICvAnalysisClient aiClient,
        IOptions<GeminiOptions>? geminiOptions = null,
        ILogger<CandidateCvReviewsController>? logger = null)
    {
        _reviewRepo = reviewRepo;
        _docRepo = docRepo;
        _storage = storage;
        _aiClient = aiClient;
        _geminiOptions = geminiOptions?.Value ?? new GeminiOptions();
        _logger = logger ?? NullLogger<CandidateCvReviewsController>.Instance;
    }

    [HttpPost]
    [EnableRateLimiting("ai-cv-review")]
    public async Task<ActionResult<CandidateCvReviewResponse>> CreateReview(
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] CreateCandidateCvReviewRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var userId))
        {
            return Unauthorized();
        }

        var docRecord = request?.DocumentId.HasValue == true
            ? await _docRepo.GetDocumentByIdAsync(userId, request.DocumentId.Value, cancellationToken)
            : await _docRepo.GetCurrentCvAsync(userId, cancellationToken);

        if (docRecord is null)
        {
            return NotFound(new { message = "Document not found." });
        }

        if (!string.Equals(docRecord.Kind, CandidateDocumentKinds.Cv, StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(new { message = "Selected document is not a CV." });
        }

        var review = await _reviewRepo.CreateCandidateReviewAsync(
            userId,
            docRecord.Id,
            _geminiOptions.Provider,
            _geminiOptions.Model,
            _geminiOptions.PromptVersion,
            cancellationToken);

        try
        {
            await _reviewRepo.UpdateCandidateReviewAsync(
                review.Id,
                CvReviewStatuses.Processing,
                null,
                null,
                null,
                null,
                cancellationToken);

            await using var stream = await _storage.OpenReadAsync(docRecord.StorageKey, cancellationToken);
            if (stream is null)
            {
                _logger.LogError("CV file missing in storage for review {ReviewId}, document {DocumentId}.", review.Id, docRecord.Id);
                throw new AiAnalysisException("Soubor životopisu nebyl v úložišti nalezen.");
            }

            var aiResult = await _aiClient.AnalyzeCandidateCvAsync(stream, docRecord.MimeType, cancellationToken);
            var clampedScore = Math.Clamp(aiResult.Score, (short)0, (short)100);

            await _reviewRepo.UpdateCandidateReviewAsync(
                review.Id,
                CvReviewStatuses.Succeeded,
                clampedScore,
                aiResult.Result,
                null,
                aiResult.Metadata,
                cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await _reviewRepo.UpdateCandidateReviewAsync(
                review.Id,
                CvReviewStatuses.Failed,
                null,
                null,
                "Analýza byla zrušena.",
                null,
                CancellationToken.None);
            throw;
        }
        catch (AiAnalysisException ex)
        {
            _logger.LogWarning(ex, "Candidate CV review {ReviewId} failed with controlled AI error.", review.Id);
            await _reviewRepo.UpdateCandidateReviewAsync(
                review.Id,
                CvReviewStatuses.Failed,
                null,
                null,
                ex.UserMessage,
                null,
                CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error during candidate CV review {ReviewId}.", review.Id);
            await _reviewRepo.UpdateCandidateReviewAsync(
                review.Id,
                CvReviewStatuses.Failed,
                null,
                null,
                "Analýzu životopisu se nepodařilo dokončit. Zkuste to prosím později.",
                null,
                CancellationToken.None);
        }

        var updated = await _reviewRepo.GetCandidateReviewByIdAsync(review.Id, userId, CancellationToken.None);
        return Ok(updated ?? review);
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<CandidateCvReviewSummaryResponse>>> GetAll(
        [FromQuery] PageQuery? page = null,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var userId))
        {
            return Unauthorized();
        }

        var reviews = await _reviewRepo.GetCandidateReviewsAsync(userId, page ?? new(), cancellationToken);
        return Ok(reviews);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<CandidateCvReviewResponse>> Get(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var userId))
        {
            return Unauthorized();
        }

        var review = await _reviewRepo.GetCandidateReviewByIdAsync(id, userId, cancellationToken);
        return review is not null ? Ok(review) : NotFound(new { message = "CV review not found." });
    }

    private bool TryGetUserId(out Guid userId)
    {
        var raw = User.FindFirstValue(JwtRegisteredClaimNames.Sub)
            ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(raw, out userId);
    }
}
