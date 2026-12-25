using System.ComponentModel.DataAnnotations;

namespace Portal.Contracts.Companies;

public sealed class CreateCompanyRequest
{
    [Required(ErrorMessage = "Zadejte název firmy."), MaxLength(200)]
    public string Name { get; set; } = "";

    [MaxLength(50)]
    public string? RegistrationNumber { get; set; }

    [Required(ErrorMessage = "Zadejte kód země."), RegularExpression("^[A-Z]{2}$", ErrorMessage = "Kód země musí mít dvě velká písmena.")]
    public string CountryCode { get; set; } = "";

    [MaxLength(10000)]
    public string? Description { get; set; }

    [Url(ErrorMessage = "Zadejte platnou webovou adresu."), MaxLength(2048), RegularExpression("^https?://.+", ErrorMessage = "Adresu začněte http:// nebo https://.")]
    public string? WebsiteUrl { get; set; }

    [MaxLength(500)]
    public string? Address { get; set; }
}

public sealed record CompanyResponse(
    Guid Id,
    string Name,
    string? RegistrationNumber,
    string CountryCode,
    string? Description,
    string? WebsiteUrl,
    string? Address,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record CompanyMembershipResponse(
    CompanyResponse Company,
    CompanyMemberResponse Membership);
