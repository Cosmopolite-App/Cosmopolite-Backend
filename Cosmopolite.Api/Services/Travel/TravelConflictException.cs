namespace Cosmopolite.Api.Services.Travel;

public sealed class TravelConflictException : Exception
{
    public TravelConflictException(string message)
        : base(message)
    {
    }
}