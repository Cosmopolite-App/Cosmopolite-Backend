using Cosmopolite.Api.Data;
using Cosmopolite.Api.DTOs.Travel;
using Cosmopolite.Api.Models.Travel;
using Microsoft.EntityFrameworkCore;

namespace Cosmopolite.Api.Services.Travel;

public sealed class TripService : ITripService
{
    private readonly AppDbContext _dbContext;

    public TripService(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    // GET ALL

    public async Task<IReadOnlyList<TripResponse>> GetAllAsync(
        Guid userId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var trips = await ActiveTrips(userId)
            .AsNoTracking()
            .Include(x => x.Countries
                .Where(c => c.DeletedAtUtc == null))
            .OrderByDescending(x => x.StartDate)
            .ThenByDescending(x => x.CreatedAtUtc)
            .ThenBy(x => x.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return trips
            .Select(MapToResponse)
            .ToList();
    }

    // GET BY ID

    public async Task<TripResponse?> GetByIdAsync(
        Guid userId,
        Guid tripId,
        CancellationToken cancellationToken = default)
    {
        var trip = await ActiveTrips(userId)
            .AsNoTracking()
            .Include(x => x.Countries
                .Where(c => c.DeletedAtUtc == null))
            .SingleOrDefaultAsync(
                x => x.Id == tripId,
                cancellationToken);

        return trip is null
            ? null
            : MapToResponse(trip);
    }

    // CREATE

    public async Task<TripResponse> CreateAsync(
        Guid userId,
        CreateTripRequest request,
        CancellationToken cancellationToken = default)
    {
        ValidateCountries(request.Countries);

        if (request.Countries.Any(x => x.Id.HasValue))
        {
            throw new TravelValidationException(
                "New country entries cannot contain existing IDs.");
        }

        var trip = new Trip
        {
            UserId = userId
        };

        ApplyTripProperties(trip, request);

        foreach (var countryRequest in request.Countries)
        {
            var country = CreateCountry(
                trip.Id,
                countryRequest);

            trip.Countries.Add(country);
        }

        _dbContext.Trips.Add(trip);

        await _dbContext.SaveChangesAsync(
            cancellationToken);

        return MapToResponse(trip);
    }

    // UPDATE

    public async Task<TripResponse?> UpdateAsync(
        Guid userId,
        Guid tripId,
        UpdateTripRequest request,
        CancellationToken cancellationToken = default)
    {
        var trip = await ActiveTrips(userId)
            .Include(x => x.Countries
                .Where(c => c.DeletedAtUtc == null))
            .SingleOrDefaultAsync(
                x => x.Id == tripId,
                cancellationToken);

        if (trip is null)
            return null;

        EnsureVersion(trip, request.Version);

        ValidateCountries(request.Countries);

        var existingCountries = trip.Countries
            .ToDictionary(x => x.Id);

        foreach (var countryRequest in request.Countries)
        {
            if (countryRequest.Id.HasValue &&
                !existingCountries.ContainsKey(
                    countryRequest.Id.Value))
            {
                throw new TravelValidationException(
                    "A country entry does not belong to this trip.");
            }
        }

        await ValidateExistingVisitsAsync(
            trip.Id,
            userId,
            request,
            cancellationToken);

        ApplyTripProperties(trip, request);

        UpdateCountries(trip, request.Countries);

        // Force a parent update even if only
        // country entries have changed.

        _dbContext.Entry(trip)
            .Property(x => x.UpdatedAtUtc)
            .IsModified = true;

        await _dbContext.SaveChangesAsync(
            cancellationToken);

        return MapToResponse(trip);
    }

    // DELETE

    public async Task<bool> DeleteAsync(
        Guid userId,
        Guid tripId,
        long version,
        CancellationToken cancellationToken = default)
    {
        var trip = await ActiveTrips(userId)
            .Include(x => x.Countries
                .Where(c => c.DeletedAtUtc == null))
            .Include(x => x.Visits
                .Where(v => v.DeletedAtUtc == null))
            .AsSplitQuery()
            .SingleOrDefaultAsync(
                x => x.Id == tripId,
                cancellationToken);

        if (trip is null)
            return false;

        EnsureVersion(trip, version);

        var now = DateTime.UtcNow;

        trip.DeletedAtUtc = now;

        foreach (var country in trip.Countries)
        {
            country.DeletedAtUtc = now;
        }

        foreach (var visit in trip.Visits)
        {
            visit.DeletedAtUtc = now;
        }
        
        var affectedPlaceIds = trip.Visits
            .Select(x => x.PlaceId)
            .Distinct()
            .ToList();

        if (affectedPlaceIds.Count > 0)
        {
            var affectedPlaces = await _dbContext.Places
                .Where(x =>
                    x.UserId == userId &&
                    x.DeletedAtUtc == null &&
                    affectedPlaceIds.Contains(x.Id))
                .ToListAsync(cancellationToken);

            foreach (var place in affectedPlaces)
            {
                _dbContext.Entry(place)
                    .Property(x => x.UpdatedAtUtc)
                    .IsModified = true;
            }
        }

        await _dbContext.SaveChangesAsync(
            cancellationToken);

        return true;
    }

    // PRIVATE HELPERS

    private IQueryable<Trip> ActiveTrips(Guid userId)
    {
        return _dbContext.Trips.Where(x =>
            x.UserId == userId &&
            x.DeletedAtUtc == null);
    }

    private static void EnsureVersion(
        Trip trip,
        long expectedVersion)
    {
        if (trip.Version != expectedVersion)
        {
            throw new DbUpdateConcurrencyException(
                "The trip has been modified by another operation.");
        }
    }

    private static void ValidateCountries(
        IEnumerable<TripCountryRequest> countries)
    {
        foreach (var country in countries)
        {
            if (!CountryCodeValidator.IsValid(
                    country.CountryCode))
            {
                throw new TravelValidationException(
                    $"Invalid country code: {country.CountryCode}.");
            }
        }
    }

    private static void ApplyTripProperties(
        Trip trip,
        TripWriteRequest request)
    {
        trip.Title = request.Title.Trim();
        trip.StartDate = request.StartDate;
        trip.EndDate = request.EndDate;

        trip.Status = Enum.Parse<TripStatus>(
            request.Status,
            ignoreCase: true);

        trip.Note = NormalizeOptionalText(request.Note);

        trip.Emotion =
            NormalizeOptionalText(request.Emotion);
    }

    private static TripCountry CreateCountry(
        Guid tripId,
        TripCountryRequest request)
    {
        return new TripCountry
        {
            TripId = tripId,

            CountryCode =
                CountryCodeValidator.Normalize(
                    request.CountryCode),

            ArrivalDate = request.ArrivalDate,

            DepartureDate = request.DepartureDate
        };
    }

    private void UpdateCountries(
        Trip trip,
        IReadOnlyCollection<TripCountryRequest> requests)
    {
        var now = DateTime.UtcNow;

        var existingCountries = trip.Countries
            .Where(x => x.DeletedAtUtc == null)
            .ToDictionary(x => x.Id);

        var retainedIds = requests
            .Where(x => x.Id.HasValue)
            .Select(x => x.Id!.Value)
            .ToHashSet();

        // Soft-delete removed country entries.

        foreach (var country in existingCountries.Values)
        {
            if (!retainedIds.Contains(country.Id))
            {
                country.DeletedAtUtc = now;
            }
        }

        // Update existing or create new entries.

        foreach (var request in requests)
        {
            if (request.Id is Guid countryId)
            {
                var country = existingCountries[countryId];

                country.CountryCode =
                    CountryCodeValidator.Normalize(
                        request.CountryCode);

                country.ArrivalDate =
                    request.ArrivalDate;

                country.DepartureDate =
                    request.DepartureDate;
            }
            else
            {
                var country = CreateCountry(
                    trip.Id,
                    request);

                trip.Countries.Add(country);

                _dbContext.TripCountries.Add(country);
            }
        }
    }

    private async Task ValidateExistingVisitsAsync(
        Guid tripId,
        Guid userId,
        TripWriteRequest request,
        CancellationToken cancellationToken)
    {
        var visits = _dbContext.Visits.Where(x =>
            x.TripId == tripId &&
            x.UserId == userId &&
            x.DeletedAtUtc == null);

        if (string.Equals(
                request.Status,
                "Planned",
                StringComparison.OrdinalIgnoreCase))
        {
            if (await visits.AnyAsync(cancellationToken))
            {
                throw new TravelValidationException(
                    "A trip with recorded visits cannot be planned.");
            }
        }

        if (request.StartDate is DateOnly startDate)
        {
            if (await visits.AnyAsync(
                    x => x.VisitedAt < startDate,
                    cancellationToken))
            {
                throw new TravelValidationException(
                    "The start date excludes existing visits.");
            }
        }

        if (request.EndDate is DateOnly endDate)
        {
            if (await visits.AnyAsync(
                    x => x.VisitedAt > endDate,
                    cancellationToken))
            {
                throw new TravelValidationException(
                    "The end date excludes existing visits.");
            }
        }
    }

    private static string? NormalizeOptionalText(
        string? value)
    {
        return string.IsNullOrWhiteSpace(value)
            ? null
            : value.Trim();
    }

    private static DateTime AsUtc(DateTime value)
    {
        return DateTime.SpecifyKind(
            value,
            DateTimeKind.Utc);
    }

    private static TripResponse MapToResponse(Trip trip)
    {
        var countries = trip.Countries
            .Where(x => x.DeletedAtUtc == null)
            .OrderBy(x => x.ArrivalDate)
            .ThenBy(x => x.CreatedAtUtc)
            .ThenBy(x => x.Id)
            .Select(x => new TripCountryDto(
                x.Id,
                x.CountryCode,
                x.ArrivalDate,
                x.DepartureDate,
                AsUtc(x.CreatedAtUtc),
                AsUtc(x.UpdatedAtUtc),
                x.Version))
            .ToList();

        return new TripResponse(
            trip.Id,
            trip.Title,
            trip.StartDate,
            trip.EndDate,
            trip.Status.ToString(),
            trip.Note,
            trip.Emotion,
            AsUtc(trip.CreatedAtUtc),
            AsUtc(trip.UpdatedAtUtc),
            trip.Version,
            countries);
    }
}