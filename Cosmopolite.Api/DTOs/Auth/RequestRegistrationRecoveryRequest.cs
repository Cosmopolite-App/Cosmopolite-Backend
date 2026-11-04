using System.ComponentModel.DataAnnotations;

namespace Cosmopolite.Api.DTOs.Auth;

public sealed class RequestRegistrationRecoveryRequest
{
    [Required]
    [EmailAddress]
    [MaxLength(256)]
    public string Email { get; set; } = string.Empty;
}