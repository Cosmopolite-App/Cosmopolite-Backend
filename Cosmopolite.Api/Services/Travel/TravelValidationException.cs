namespace Cosmopolite.Api.Services.Travel;

public sealed class TravelValidationException : Exception
{
    public TravelValidationException(string message)
        : base(message)
    {
    }
}