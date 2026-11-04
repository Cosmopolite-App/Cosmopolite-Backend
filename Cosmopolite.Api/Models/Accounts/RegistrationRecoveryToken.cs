namespace Cosmopolite.Api.Models.Accounts;

public class RegistrationRecoveryToken
{
    public Guid Id { get; set; } = Guid.NewGuid();
    
    public Guid UserId { get; set; }

    public ApplicationUser User { get; set; } = null!;
    
    public string TokenHash { get; set; } = string.Empty;
    
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    
    public DateTime ExpiresAtUtc { get; set; }
    
    public DateTime? ConsumedAtUtc { get; set; }
    
    public DateTime? RevokedAtUtc { get; set; }
}