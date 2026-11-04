using Cosmopolite.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Cosmopolite.Api.Services.Auth;

public sealed class UnconfirmedAccountCleanupService
{
    private readonly AppDbContext _db;

    public UnconfirmedAccountCleanupService(AppDbContext db)
    {
        _db = db;
    }

    public async Task<int> CleanupAsync(
        CancellationToken cancellationToken = default)
    {
        var cutoff = DateTime.UtcNow.AddDays(-7);

        return await _db.Users
            .Where(user =>
                !user.EmailConfirmed &&
                user.DeletedAtUtc == null &&
                user.CreatedAtUtc <= cutoff)
            .ExecuteDeleteAsync(cancellationToken);
    }
}