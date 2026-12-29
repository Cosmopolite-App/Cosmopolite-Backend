using System.ComponentModel.DataAnnotations;

namespace Cosmopolite.Api.DTOs.Travel;

public class CreateVisitRequest
{
    [Required]
    public Guid PlaceId { get; init; }

    public Guid? TripId { get; init; }

    [Required]
    public DateOnly? VisitedAt { get; init; }

    [StringLength(10000)]
    public string? Note { get; init; }

    [StringLength(30)]
    public string? Emotion { get; init; }

    [Range(1, 5)]
    public byte? Rating { get; init; }
}

public sealed class UpdateVisitRequest : CreateVisitRequest
{
    [Range(typeof(long), "1", "9223372036854775807")]
    public long Version { get; init; }
}

public sealed record VisitResponse(
    Guid Id,
    Guid PlaceId,
    Guid? TripId,
    DateOnly VisitedAt,
    string? Note,
    string? Emotion,
    byte? Rating,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    long Version
);