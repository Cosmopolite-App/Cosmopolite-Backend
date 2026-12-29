using Cosmopolite.Api.DTOs.Travel;

namespace Cosmopolite.Api.Services.Travel;

public interface IPlaceService
{
    Task<IReadOnlyList<PlaceResponse>> GetAllAsync(
        Guid userId,
        string? countryCode,
        string? city,
        bool visitedOnly,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<PlaceResponse?> GetByIdAsync(
        Guid userId,
        Guid placeId,
        CancellationToken cancellationToken = default);

    Task<PlaceResponse> CreateAsync(
        Guid userId,
        CreatePlaceRequest request,
        CancellationToken cancellationToken = default);

    Task<PlaceResponse?> UpdateAsync(
        Guid userId,
        Guid placeId,
        UpdatePlaceRequest request,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(
        Guid userId,
        Guid placeId,
        long version,
        CancellationToken cancellationToken = default);
}