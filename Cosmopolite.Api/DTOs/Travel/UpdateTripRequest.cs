using System.ComponentModel.DataAnnotations;

namespace Cosmopolite.Api.DTOs.Travel;

public sealed class UpdateTripRequest : TripWriteRequest
{
    [Range(typeof(long), "1", "9223372036854775807")]
    public long Version { get; init; }
}