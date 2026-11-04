using System.ComponentModel.DataAnnotations;

namespace Cosmopolite.Api.DTOs.Auth;

public sealed class CompleteRegistrationRecoveryRequest
{
    [Required]
    [RegularExpression("^[A-Fa-f0-9]{64}")]
    public string Token { get; set; } = string.Empty;
    
    [Required]
    [StringLength(80, MinimumLength = 3)]
    public string DisplayName { get; set; } = string.Empty;
    
    [Required]
    public string NewPassword { get; set; } = string.Empty;
}