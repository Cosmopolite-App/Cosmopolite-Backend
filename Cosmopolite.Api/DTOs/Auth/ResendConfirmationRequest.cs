using System.ComponentModel.DataAnnotations;

namespace Cosmopolite.Api.DTOs.Auth;

public sealed class ResendConfirmationRequest
{
    [Required]
    [RegularExpression(@"^[A-F0-9]{64}$", ErrorMessage = "Invalid verification token format.")]
    public string VerificationToken { get; set; } = string.Empty;
}