using Cosmopolite.Api.DTOs.Travel;

namespace Cosmopolite.Api.Services.Travel;

public interface ITripService
{
    Task<IReadOnlyList<TripResponse>> GetAllAsync(
        Guid userId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<TripResponse?> GetByIdAsync(
        Guid userId,
        Guid tripId,
        CancellationToken cancellationToken = default);

    Task<TripResponse> CreateAsync(
        Guid userId,
        CreateTripRequest request,
        CancellationToken cancellationToken = default);

    Task<TripResponse?> UpdateAsync(
        Guid userId,
        Guid tripId,
        UpdateTripRequest request,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(
        Guid userId,
        Guid tripId,
        long version,
        CancellationToken cancellationToken = default);
}