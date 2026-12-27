namespace Cosmopolite.Api.DTOs.Travel;

public sealed record TripResponse(
    Guid Id,
    string Title,
    DateOnly? StartDate,
    DateOnly? EndDate,
    string Status,
    string? Note,
    string? Emotion,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    long Version,
    IReadOnlyList<TripCountryDto> Countries
);