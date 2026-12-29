using Cosmopolite.Api.Data;
using Cosmopolite.Api.DTOs.Travel;
using Cosmopolite.Api.Models.Travel;
using Microsoft.EntityFrameworkCore;

namespace Cosmopolite.Api.Services.Travel;

public sealed class PlaceService : IPlaceService
{
    private readonly AppDbContext _dbContext;

    public PlaceService(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    // GET ALL

    public async Task<IReadOnlyList<PlaceResponse>> GetAllAsync(
        Guid userId,
        string? countryCode,
        string? city,
        bool visitedOnly,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var query = ActivePlaces(userId)
            .AsNoTracking();

        if (!string.IsNullOrWhiteSpace(countryCode))
        {
            var normalizedCode =
                CountryCodeValidator.Normalize(countryCode);

            query = query.Where(
                x => x.CountryCode == normalizedCode);
        }

        if (!string.IsNullOrWhiteSpace(city))
        {
            var normalizedCity = city.Trim();

            query = query.Where(
                x => x.City == normalizedCity);
        }

        if (visitedOnly)
        {
            query = query.Where(x =>
                x.Visits.Any(v =>
                    v.DeletedAtUtc == null &&
                    (v.TripId == null ||
                     v.Trip!.DeletedAtUtc == null)));
        }

        var places = await query
            .OrderBy(x => x.CountryCode)
            .ThenBy(x => x.City)
            .ThenBy(x => x.Name)
            .ThenBy(x => x.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return places
            .Select(MapToResponse)
            .ToList();
    }

    // GET BY ID

    public async Task<PlaceResponse?> GetByIdAsync(
        Guid userId,
        Guid placeId,
        CancellationToken cancellationToken = default)
    {
        var place = await ActivePlaces(userId)
            .AsNoTracking()
            .SingleOrDefaultAsync(
                x => x.Id == placeId,
                cancellationToken);

        return place is null
            ? null
            : MapToResponse(place);
    }

    // CREATE

    public async Task<PlaceResponse> CreateAsync(
        Guid userId,
        CreatePlaceRequest request,
        CancellationToken cancellationToken = default)
    {
        var place = new Place
        {
            UserId = userId
        };

        ApplyProperties(place, request);

        _dbContext.Places.Add(place);

        await _dbContext.SaveChangesAsync(
            cancellationToken);

        return MapToResponse(place);
    }

    // UPDATE

    public async Task<PlaceResponse?> UpdateAsync(
        Guid userId,
        Guid placeId,
        UpdatePlaceRequest request,
        CancellationToken cancellationToken = default)
    {
        var place = await ActivePlaces(userId)
            .SingleOrDefaultAsync(
                x => x.Id == placeId,
                cancellationToken);

        if (place is null)
            return null;

        EnsureVersion(place, request.Version);

        ApplyProperties(place, request);

        await _dbContext.SaveChangesAsync(
            cancellationToken);

        return MapToResponse(place);
    }

    // DELETE

    public async Task<bool> DeleteAsync(
        Guid userId,
        Guid placeId,
        long version,
        CancellationToken cancellationToken = default)
    {
        var place = await ActivePlaces(userId)
            .SingleOrDefaultAsync(
                x => x.Id == placeId,
                cancellationToken);

        if (place is null)
            return false;

        EnsureVersion(place, version);

        var hasVisits = await _dbContext.Visits.AnyAsync(
            x => x.UserId == userId &&
                 x.PlaceId == placeId &&
                 x.DeletedAtUtc == null,
            cancellationToken);

        if (hasVisits)
        {
            throw new TravelConflictException(
                "The place contains active visits. " +
                "Remove or reassign these visits first.");
        }

        place.DeletedAtUtc = DateTime.UtcNow;

        await _dbContext.SaveChangesAsync(
            cancellationToken);

        return true;
    }

    // PRIVATE HELPERS

    private IQueryable<Place> ActivePlaces(Guid userId)
    {
        return _dbContext.Places.Where(x =>
            x.UserId == userId &&
            x.DeletedAtUtc == null);
    }

    private static void EnsureVersion(
        Place place,
        long expectedVersion)
    {
        if (place.Version != expectedVersion)
        {
            throw new DbUpdateConcurrencyException(
                "The place has been modified.");
        }
    }

    private static void ApplyProperties(
        Place place,
        CreatePlaceRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            throw new TravelValidationException(
                "Place name cannot be empty.");
        }

        if (request.Latitude is not decimal latitude ||
            latitude < -90 ||
            latitude > 90)
        {
            throw new TravelValidationException(
                "Latitude must be between -90 and 90.");
        }

        if (request.Longitude is not decimal longitude ||
            longitude < -180 ||
            longitude > 180)
        {
            throw new TravelValidationException(
                "Longitude must be between -180 and 180.");
        }

        place.Name = request.Name.Trim();

        place.CountryCode =
            CountryCodeValidator.Normalize(
                request.CountryCode);

        place.City = string.IsNullOrWhiteSpace(request.City)
            ? null
            : request.City.Trim();

        place.Latitude = decimal.Round(
            latitude,
            6,
            MidpointRounding.AwayFromZero);

        place.Longitude = decimal.Round(
            longitude,
            6,
            MidpointRounding.AwayFromZero);
    }

    private static DateTime AsUtc(DateTime value)
    {
        return DateTime.SpecifyKind(
            value,
            DateTimeKind.Utc);
    }

    private static PlaceResponse MapToResponse(Place place)
    {
        return new PlaceResponse(
            place.Id,
            place.Name,
            place.CountryCode,
            place.City,
            place.Latitude,
            place.Longitude,
            AsUtc(place.CreatedAtUtc),
            AsUtc(place.UpdatedAtUtc),
            place.Version);
    }
}