namespace Cosmopolite.Api.Models.Travel;

public interface ITravelEntity
{
    Guid Id { get; set; }

    DateTime CreatedAtUtc { get; set; }

    DateTime UpdatedAtUtc { get; set; }

    DateTime? DeletedAtUtc { get; set; }

    long Version { get; set; }
}