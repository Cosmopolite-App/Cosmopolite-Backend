using System.ComponentModel.DataAnnotations;

namespace Cosmopolite.Api.DTOs.Auth;

public sealed class LoginRequest
{
    [Required]
    [EmailAddress]
    [MaxLength(256)]
    public string Email { get; set; } = string.Empty;
    
    [Required]
    public string Password { get; set; } = string.Empty;
    
    [MaxLength(120)]
    public string? DeviceName { get; set; }
    
    [MaxLength(120)]
    public string? Platform { get; set; }
    
    [MaxLength(120)]
    public string? OperatingSystem { get; set; }
    
    [MaxLength(32)]
    public string? AppVersion { get; set; }
}