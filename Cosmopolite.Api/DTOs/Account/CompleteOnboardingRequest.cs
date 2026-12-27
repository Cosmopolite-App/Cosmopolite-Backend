

using System.ComponentModel.DataAnnotations;

namespace Cosmopolite.Api.DTOs.Account;

public sealed class CompleteOnboardingRequest
{
    [Required]
    [StringLength(80, MinimumLength = 3)]
    public string DisplayName { get; set; } = string.Empty;

    [Required]
    [RegularExpression("^[A-Za-z]{2}$")]
    public string CountryOfOriginCode { get; set; } = string.Empty;
}