using Cosmopolite.Api.Models.Accounts;

namespace Cosmopolite.Api.Models.Travel;

public class Visit : ITravelEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid UserId { get; set; }

    public Guid PlaceId { get; set; }

    public Guid? TripId { get; set; }

    public DateOnly VisitedAt { get; set; }

    public string? Note { get; set; }

    public string? Emotion { get; set; }

    public byte? Rating { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? DeletedAtUtc { get; set; }

    public long Version { get; set; } = 1;

    // Navigation properties

    public ApplicationUser User { get; set; } = null!;

    public Place Place { get; set; } = null!;

    public Trip? Trip { get; set; }
}