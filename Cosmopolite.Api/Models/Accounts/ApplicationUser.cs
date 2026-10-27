using Microsoft.AspNetCore.Identity;

namespace Cosmopolite.Api.Models.Accounts;

public class ApplicationUser : IdentityUser<Guid>
{
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? DeletedAtUtc { get; set; }

    // incorrect verification
    public int EmailConfirmationFailedAttempts { get; set; } = 0;
    public DateTime? EmailConfirmationLockedUntilUtc { get; set; }
    
    // pin resending
    public int EmailConfirmationResendCount { get; set; } = 0;
    public DateTime? EmailConfirmationResendWindowStartUtc { get; set; }
    
    public UserProfile? Profile { get; set; }
    
    public ICollection<RefreshToken> RefreshTokens { get; set; } = new List<RefreshToken>();
    public ICollection<EmailVerificationSession> EmailVerificationSessions { get; set; } = new List<EmailVerificationSession>();
}