namespace Cosmopolite.Api.DTOs.Travel;

public sealed record TripCountryDto(
    Guid Id,
    string CountryCode,
    DateOnly? ArrivalDate,
    DateOnly? DepartureDate,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    long Version
);