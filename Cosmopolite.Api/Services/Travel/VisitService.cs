using Cosmopolite.Api.Data;
using Cosmopolite.Api.DTOs.Travel;
using Cosmopolite.Api.Models.Travel;
using Microsoft.EntityFrameworkCore;

namespace Cosmopolite.Api.Services.Travel;

public sealed class VisitService : IVisitService
{
    private readonly AppDbContext _dbContext;

    public VisitService(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    // GET ALL

    public async Task<IReadOnlyList<VisitResponse>> GetAllAsync(
        Guid userId,
        Guid? placeId,
        Guid? tripId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var query = ActiveVisits(userId)
            .AsNoTracking();

        if (placeId.HasValue)
        {
            query = query.Where(
                x => x.PlaceId == placeId.Value);
        }

        if (tripId.HasValue)
        {
            query = query.Where(
                x => x.TripId == tripId.Value);
        }

        var visits = await query
            .OrderByDescending(x => x.VisitedAt)
            .ThenByDescending(x => x.CreatedAtUtc)
            .ThenBy(x => x.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return visits
            .Select(MapToResponse)
            .ToList();
    }

    // GET BY ID

    public async Task<VisitResponse?> GetByIdAsync(
        Guid userId,
        Guid visitId,
        CancellationToken cancellationToken = default)
    {
        var visit = await ActiveVisits(userId)
            .AsNoTracking()
            .SingleOrDefaultAsync(
                x => x.Id == visitId,
                cancellationToken);

        return visit is null
            ? null
            : MapToResponse(visit);
    }

    // CREATE

    public async Task<VisitResponse> CreateAsync(
        Guid userId,
        CreateVisitRequest request,
        CancellationToken cancellationToken = default)
    {
        var place = await GetOwnedPlaceAsync(
            userId,
            request.PlaceId,
            cancellationToken);

        var trip = await GetOwnedTripAsync(
            userId,
            request.TripId,
            cancellationToken);

        var visitedAt = ValidateVisit(request, trip);

        var visit = new Visit
        {
            UserId = userId
        };

        ApplyProperties(visit, request, visitedAt);

        _dbContext.Visits.Add(visit);

        Touch(place);
        Touch(trip);

        await _dbContext.SaveChangesAsync(
            cancellationToken);

        return MapToResponse(visit);
    }

    // UPDATE

    public async Task<VisitResponse?> UpdateAsync(
        Guid userId,
        Guid visitId,
        UpdateVisitRequest request,
        CancellationToken cancellationToken = default)
    {
        var visit = await ActiveVisits(userId)
            .SingleOrDefaultAsync(
                x => x.Id == visitId,
                cancellationToken);

        if (visit is null)
            return null;

        EnsureVersion(visit, request.Version);

        // Load previous relationships.

        var oldPlace = await GetOwnedPlaceAsync(
            userId,
            visit.PlaceId,
            cancellationToken);

        var oldTrip = await GetOwnedTripAsync(
            userId,
            visit.TripId,
            cancellationToken);

        // Validate new relationships.

        var newPlace = request.PlaceId == visit.PlaceId
            ? oldPlace
            : await GetOwnedPlaceAsync(
                userId,
                request.PlaceId,
                cancellationToken);

        var newTrip = request.TripId == visit.TripId
            ? oldTrip
            : await GetOwnedTripAsync(
                userId,
                request.TripId,
                cancellationToken);

        var visitedAt = ValidateVisit(
            request,
            newTrip);

        ApplyProperties(
            visit,
            request,
            visitedAt);
        
        Touch(visit);

        // Update versions of affected parents.

        Touch(oldPlace);
        Touch(oldTrip);

        if (newPlace.Id != oldPlace.Id)
            Touch(newPlace);

        if (newTrip?.Id != oldTrip?.Id)
            Touch(newTrip);

        await _dbContext.SaveChangesAsync(
            cancellationToken);

        return MapToResponse(visit);
    }

    // DELETE

    public async Task<bool> DeleteAsync(
        Guid userId,
        Guid visitId,
        long version,
        CancellationToken cancellationToken = default)
    {
        var visit = await ActiveVisits(userId)
            .SingleOrDefaultAsync(
                x => x.Id == visitId,
                cancellationToken);

        if (visit is null)
            return false;

        EnsureVersion(visit, version);

        var place = await GetOwnedPlaceAsync(
            userId,
            visit.PlaceId,
            cancellationToken);

        var trip = await GetOwnedTripAsync(
            userId,
            visit.TripId,
            cancellationToken);

        visit.DeletedAtUtc = DateTime.UtcNow;

        Touch(place);
        Touch(trip);

        await _dbContext.SaveChangesAsync(
            cancellationToken);

        return true;
    }

    // QUERY HELPERS

    private IQueryable<Visit> ActiveVisits(Guid userId)
    {
        return _dbContext.Visits.Where(x =>
            x.UserId == userId &&
            x.DeletedAtUtc == null &&
            x.Place.DeletedAtUtc == null &&
            (x.TripId == null ||
             x.Trip!.DeletedAtUtc == null));
    }

    private async Task<Place> GetOwnedPlaceAsync(
        Guid userId,
        Guid placeId,
        CancellationToken cancellationToken)
    {
        if (placeId == Guid.Empty)
        {
            throw new TravelValidationException(
                "A valid place ID is required.");
        }

        var place = await _dbContext.Places
            .SingleOrDefaultAsync(
                x => x.Id == placeId &&
                     x.UserId == userId &&
                     x.DeletedAtUtc == null,
                cancellationToken);

        if (place is null)
        {
            throw new TravelValidationException(
                "The selected place is unavailable.");
        }

        return place;
    }

    private async Task<Trip?> GetOwnedTripAsync(
        Guid userId,
        Guid? tripId,
        CancellationToken cancellationToken)
    {
        if (!tripId.HasValue)
            return null;

        if (tripId.Value == Guid.Empty)
        {
            throw new TravelValidationException(
                "Invalid trip ID.");
        }

        var trip = await _dbContext.Trips
            .SingleOrDefaultAsync(
                x => x.Id == tripId.Value &&
                     x.UserId == userId &&
                     x.DeletedAtUtc == null,
                cancellationToken);

        if (trip is null)
        {
            throw new TravelValidationException(
                "The selected trip is unavailable.");
        }

        return trip;
    }

    // VALIDATION

    private static DateOnly ValidateVisit(
        CreateVisitRequest request,
        Trip? trip)
    {
        if (request.VisitedAt is not DateOnly visitedAt)
        {
            throw new TravelValidationException(
                "Visit date is required.");
        }

        if (visitedAt < new DateOnly(1000, 1, 1))
        {
            throw new TravelValidationException(
                "Visit date is outside the supported range.");
        }

        var today = DateOnly.FromDateTime(
            DateTime.UtcNow);

        if (visitedAt > today)
        {
            throw new TravelValidationException(
                "A recorded visit cannot be in the future.");
        }

        if (request.Rating is byte rating &&
            (rating < 1 || rating > 5))
        {
            throw new TravelValidationException(
                "Rating must be between 1 and 5.");
        }

        if (trip is null)
            return visitedAt;

        if (trip.Status != TripStatus.Completed)
        {
            throw new TravelValidationException(
                "A recorded visit must belong to " +
                "a completed trip.");
        }

        if (trip.StartDate is DateOnly startDate &&
            visitedAt < startDate)
        {
            throw new TravelValidationException(
                "Visit date cannot be earlier " +
                "than the trip start date.");
        }

        if (trip.EndDate is DateOnly endDate &&
            visitedAt > endDate)
        {
            throw new TravelValidationException(
                "Visit date cannot be later " +
                "than the trip end date.");
        }

        return visitedAt;
    }

    private static void EnsureVersion(
        Visit visit,
        long expectedVersion)
    {
        if (visit.Version != expectedVersion)
        {
            throw new DbUpdateConcurrencyException(
                "The visit has been modified.");
        }
    }

    // UPDATE HELPERS

    private static void ApplyProperties(
        Visit visit,
        CreateVisitRequest request,
        DateOnly visitedAt)
    {
        visit.PlaceId = request.PlaceId;
        visit.TripId = request.TripId;
        visit.VisitedAt = visitedAt;

        visit.Note = NormalizeOptionalText(
            request.Note);

        visit.Emotion = NormalizeOptionalText(
            request.Emotion);

        visit.Rating = request.Rating;
    }

    private void Touch(ITravelEntity? entity)
    {
        if (entity is null)
            return;

        _dbContext.Entry(entity)
            .Property(nameof(ITravelEntity.UpdatedAtUtc))
            .IsModified = true;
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

    private static VisitResponse MapToResponse(Visit visit)
    {
        return new VisitResponse(
            visit.Id,
            visit.PlaceId,
            visit.TripId,
            visit.VisitedAt,
            visit.Note,
            visit.Emotion,
            visit.Rating,
            AsUtc(visit.CreatedAtUtc),
            AsUtc(visit.UpdatedAtUtc),
            visit.Version);
    }
}