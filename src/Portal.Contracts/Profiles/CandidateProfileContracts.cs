using System.ComponentModel.DataAnnotations;

namespace Portal.Contracts.Profiles;

public sealed class UpdateCandidateProfileRequest : IValidatableObject
{
    [Required(ErrorMessage = "Zadejte jméno."), MaxLength(100)]
    public string FirstName { get; set; } = "";

    [Required(ErrorMessage = "Zadejte příjmení."), MaxLength(100)]
    public string LastName { get; set; } = "";

    [MaxLength(30)]
    [RegularExpression(@"^\s*(?:\+?[0-9(][0-9 ()\-]{4,29})?\s*$",
        ErrorMessage = "Telefon smí obsahovat jen číslice, mezery, +, - a závorky.")]
    public string? Phone { get; set; }

    [MaxLength(200)]
    public string? Headline { get; set; }

    [MaxLength(10000)]
    public string? Summary { get; set; }

    [MaxLength(200)]
    public string? City { get; set; }

    [RegularExpression(@"^(?:[A-Z]{2}|\s*)$")]
    public string? CountryCode { get; set; }

    [Required, MaxLength(50)]
    public List<string> Skills { get; set; } = [];

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Skills is not null)
        {
            if (Skills.Any(skill => string.IsNullOrWhiteSpace(skill) || skill.Length > 100))
                yield return new ValidationResult("Každá dovednost musí mít 1 až 100 znaků.",
                    [nameof(Skills)]);

            if (Skills.Select(skill => skill?.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != Skills.Count)
                yield return new ValidationResult("Každou dovednost zadejte jen jednou.",
                    [nameof(Skills)]);
        }
    }
}

public sealed record CandidateProfileResponse(
    Guid UserId,
    string Email,
    string FirstName,
    string LastName,
    string? Phone,
    string? Headline,
    string? Summary,
    string? City,
    string? CountryCode,
    IReadOnlyList<string> Skills,
    IReadOnlyList<CandidateExperienceResponse> Experiences,
    IReadOnlyList<CandidateEducationResponse> Education,
    Guid? CurrentCvId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);
