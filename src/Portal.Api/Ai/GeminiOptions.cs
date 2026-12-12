using System.ComponentModel.DataAnnotations;

namespace Portal.Api.Ai;

public sealed class GeminiOptions
{
    public const string SectionName = "Gemini";

    [Required]
    public string Provider { get; set; } = "Gemini";

    public string ApiKey { get; set; } = string.Empty;

    [Required, RegularExpression(@"^[a-zA-Z0-9._-]{1,100}$",
        ErrorMessage = "Gemini:Model contains invalid characters.")]
    public string Model { get; set; } = "gemini-3.8-flash";

    [Required, MaxLength(50)]
    public string PromptVersion { get; set; } = "v1";
}
