using System.ComponentModel.DataAnnotations;

namespace Cosmopolite.Api.DTOs.Travel;

public class CreatePlaceRequest
{
    [Required]
    [StringLength(200)]
    public string Name { get; init; } = string.Empty;

    [Required]
    [StringLength(2, MinimumLength = 2)]
    public string CountryCode { get; init; } = string.Empty;

    [StringLength(120)]
    public string? City { get; init; }

    [Required]
    [Range(typeof(decimal), "-90", "90")]
    public decimal? Latitude { get; init; }

    [Required]
    [Range(typeof(decimal), "-180", "180")]
    public decimal? Longitude { get; init; }
}

public sealed class UpdatePlaceRequest : CreatePlaceRequest
{
    [Range(typeof(long), "1", "9223372036854775807")]
    public long Version { get; init; }
}

public sealed record PlaceResponse(
    Guid Id,
    string Name,
    string CountryCode,
    string? City,
    decimal Latitude,
    decimal Longitude,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    long Version
);