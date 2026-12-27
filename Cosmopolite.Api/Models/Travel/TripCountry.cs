namespace Cosmopolite.Api.Models.Travel;

public class TripCountry : ITravelEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid TripId { get; set; }

    public string CountryCode { get; set; } = string.Empty;

    public DateOnly? ArrivalDate { get; set; }

    public DateOnly? DepartureDate { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? DeletedAtUtc { get; set; }

    public long Version { get; set; } = 1;

    // Navigation properties

    public Trip Trip { get; set; } = null!;
}