using System.ComponentModel.DataAnnotations;

namespace Cosmopolite.Api.DTOs.Auth;

public sealed class ResumeVerificationRequest
{
    [Required]
    [EmailAddress]
    [MaxLength(256)]
    public string Email { get; set; } = string.Empty;
    
    [Required]
    public string Password { get; set; } = string.Empty;
}