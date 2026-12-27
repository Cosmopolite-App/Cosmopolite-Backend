using Cosmopolite.Api.Models.Accounts;

namespace Cosmopolite.Api.Models.Travel;

public class Place : ITravelEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid UserId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string CountryCode { get; set; } = string.Empty;

    public string? City { get; set; }

    public decimal Latitude { get; set; }

    public decimal Longitude { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? DeletedAtUtc { get; set; }

    public long Version { get; set; } = 1;

    // Navigation properties

    public ApplicationUser User { get; set; } = null!;

    public ICollection<Visit> Visits { get; set; }
        = new List<Visit>();
}