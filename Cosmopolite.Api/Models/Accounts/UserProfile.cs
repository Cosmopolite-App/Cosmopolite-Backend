namespace Cosmopolite.Api.Models.Accounts;

public class UserProfile
{
    public Guid UserId { get; set; }
    public ApplicationUser User { get; set; } = null!;
    
    public string DisplayName { get; set; } = string.Empty;
    public string? PublicSlug { get; set; }
    
    public string? CountryOfOriginCode { get; set; }
    public DateTime? OnboardingCompletedAtUtc { get; set; }
    
    public bool IsPublic { get; set; } = false;
    public bool AllowRecommendations { get; set; } = false;
    public bool ShowPassport { get; set; } = false;
    
    public DateTime CreatedAtUtc { get; set; } =  DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}