using System.ComponentModel.DataAnnotations;

namespace Cosmopolite.Api.DTOs.Travel;

public abstract class TripWriteRequest : IValidatableObject
{
    [Required]
    [StringLength(150)]
    public string Title { get; init; } = string.Empty;

    public DateOnly? StartDate { get; init; }

    public DateOnly? EndDate { get; init; }

    [Required]
    public string Status { get; init; } = string.Empty;

    [StringLength(10000)]
    public string? Note { get; init; }

    [StringLength(30)]
    public string? Emotion { get; init; }

    [Required]
    public List<TripCountryRequest> Countries { get; init; } = [];

    public IEnumerable<ValidationResult> Validate(
        ValidationContext validationContext)
    {
        if (string.IsNullOrWhiteSpace(Title))
        {
            yield return new ValidationResult(
                "Trip title cannot be empty.",
                [nameof(Title)]);
        }

        var isPlanned = string.Equals(
            Status,
            "Planned",
            StringComparison.OrdinalIgnoreCase);

        var isCompleted = string.Equals(
            Status,
            "Completed",
            StringComparison.OrdinalIgnoreCase);

        if (!isPlanned && !isCompleted)
        {
            yield return new ValidationResult(
                "Status must be Planned or Completed.",
                [nameof(Status)]);
        }

        if (StartDate.HasValue &&
            EndDate.HasValue &&
            StartDate.Value > EndDate.Value)
        {
            yield return new ValidationResult(
                "End date cannot be earlier than start date.",
                [nameof(StartDate), nameof(EndDate)]);
        }

        if (isCompleted &&
            (!StartDate.HasValue || !EndDate.HasValue))
        {
            yield return new ValidationResult(
                "Completed trips require start and end dates.",
                [nameof(StartDate), nameof(EndDate)]);
        }

        if (Countries is null)
        {
            yield break;
        }

        if (Countries.Count > 250)
        {
            yield return new ValidationResult(
                "A trip cannot contain more than 250 country entries.",
                [nameof(Countries)]);
        }

        if (isCompleted && Countries.Count == 0)
        {
            yield return new ValidationResult(
                "Completed trips must include at least one country.",
                [nameof(Countries)]);
        }

        var existingIds = new HashSet<Guid>();

        foreach (var country in Countries)
        {
            if (country is null)
            {
                yield return new ValidationResult(
                    "Country entries cannot be null.",
                    [nameof(Countries)]);

                continue;
            }

            if (country.Id is Guid countryId &&
                (countryId == Guid.Empty ||
                 !existingIds.Add(countryId)))
            {
                yield return new ValidationResult(
                    "Invalid or duplicated country entry ID.",
                    [nameof(Countries)]);
            }

            if (country.ArrivalDate.HasValue &&
                country.DepartureDate.HasValue &&
                country.ArrivalDate.Value >
                country.DepartureDate.Value)
            {
                yield return new ValidationResult(
                    "Departure date cannot be earlier than arrival date.",
                    [nameof(Countries)]);
            }

            foreach (var date in new[]
                     {
                         country.ArrivalDate,
                         country.DepartureDate
                     })
            {
                if (!date.HasValue)
                    continue;

                if ((StartDate.HasValue &&
                     date.Value < StartDate.Value) ||
                    (EndDate.HasValue &&
                     date.Value > EndDate.Value))
                {
                    yield return new ValidationResult(
                        "Country dates must be within the trip date range.",
                        [nameof(Countries)]);
                }
            }
        }
    }
}