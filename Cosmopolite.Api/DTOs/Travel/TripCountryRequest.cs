using System.ComponentModel.DataAnnotations;

namespace Cosmopolite.Api.DTOs.Travel;

public sealed class TripCountryRequest
{
    public Guid? Id { get; init; }

    [Required]
    [StringLength(2, MinimumLength = 2)]
    public string CountryCode { get; init; } = string.Empty;

    public DateOnly? ArrivalDate { get; init; }

    public DateOnly? DepartureDate { get; init; }
}