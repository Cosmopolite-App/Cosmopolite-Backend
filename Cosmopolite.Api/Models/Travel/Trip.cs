using Cosmopolite.Api.Models.Accounts;

namespace Cosmopolite.Api.Models.Travel;

public class Trip : ITravelEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid UserId { get; set; }

    public string Title { get; set; } = string.Empty;

    public DateOnly? StartDate { get; set; }

    public DateOnly? EndDate { get; set; }

    public TripStatus Status { get; set; } = TripStatus.Planned;

    public string? Note { get; set; }

    public string? Emotion { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? DeletedAtUtc { get; set; }

    public long Version { get; set; } = 1;

    // Navigation properties

    public ApplicationUser User { get; set; } = null!;

    public ICollection<TripCountry> Countries { get; set; }
        = new List<TripCountry>();

    public ICollection<Visit> Visits { get; set; }
        = new List<Visit>();
}