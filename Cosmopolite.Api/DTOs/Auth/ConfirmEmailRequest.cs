using System.ComponentModel.DataAnnotations;

namespace Cosmopolite.Api.DTOs.Auth;

public sealed class ConfirmEmailRequest
{
    [Required]
    [RegularExpression(@"^[A-F0-9]{64}$", ErrorMessage = "Invalid verification token format.")]
    public string VerificationToken { get; set; } = string.Empty;
    
    [Required]
    [RegularExpression(@"^[0-9]{6}$", ErrorMessage = "The code must be exactly 6 digits.")]
    public string Code { get; set; } = string.Empty;
}