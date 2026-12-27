using Cosmopolite.Api.DTOs.Travel;

namespace Cosmopolite.Api.Services.Travel;

public interface IVisitService
{
    Task<IReadOnlyList<VisitResponse>> GetAllAsync(
        Guid userId,
        Guid? placeId,
        Guid? tripId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<VisitResponse?> GetByIdAsync(
        Guid userId,
        Guid visitId,
        CancellationToken cancellationToken = default);

    Task<VisitResponse> CreateAsync(
        Guid userId,
        CreateVisitRequest request,
        CancellationToken cancellationToken = default);

    Task<VisitResponse?> UpdateAsync(
        Guid userId,
        Guid visitId,
        UpdateVisitRequest request,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(
        Guid userId,
        Guid visitId,
        long version,
        CancellationToken cancellationToken = default);
}