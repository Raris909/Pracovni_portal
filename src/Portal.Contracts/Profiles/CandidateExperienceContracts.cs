using System.ComponentModel.DataAnnotations;

namespace Portal.Contracts.Profiles;

public sealed class CandidateExperienceRequest : IValidatableObject
{
    [Required(ErrorMessage = "Doplňte zaměstnavatele."), MaxLength(200)]
    public string Employer { get; set; } = "";

    [Required(ErrorMessage = "Doplňte pracovní pozici."), MaxLength(200)]
    public string Position { get; set; } = "";

    [MaxLength(10000)]
    public string? Description { get; set; }

    public DateOnly StartDate { get; set; }

    public DateOnly? EndDate { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (StartDate == default)
            yield return new ValidationResult("Zadejte datum začátku.", [nameof(StartDate)]);

        if (EndDate.HasValue && EndDate.Value < StartDate)
            yield return new ValidationResult("Datum ukončení nesmí předcházet začátku.", [nameof(EndDate)]);
    }
}

public sealed record CandidateExperienceResponse(
    Guid Id,
    string Employer,
    string Position,
    string? Description,
    DateOnly StartDate,
    DateOnly? EndDate);
