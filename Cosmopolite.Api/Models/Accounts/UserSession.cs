using System.Runtime.InteropServices.JavaScript;

namespace Cosmopolite.Api.Models.Accounts;

public sealed class UserSession
{
    public Guid Id { get; set; } = Guid.NewGuid();
    
    public Guid UserId { get; set; }
    public ApplicationUser User { get; set; } = null!;
    
    public string DeviceName { get; set; } = "Unknown device";
    public string Platform { get; set; } = "Unknown platform";
    public string? OperatingSystem { get; set; }
    public string? AppVersion { get; set; }
    
    public DateTime CreatedAtUtc { get; set; }
    
    public DateTime LastLoginAtUtc { get; set; }
    
    public DateTime LastActivityAtUtc { get; set; }
    
    public DateTime ExpiresAtUtc { get; set; }
    
    public DateTime? RevokedAtUtc { get; set; }
}