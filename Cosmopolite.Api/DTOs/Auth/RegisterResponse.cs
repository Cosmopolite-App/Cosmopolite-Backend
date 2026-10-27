namespace Cosmopolite.Api.DTOs.Auth;

public sealed record RegisterResponse(
    Guid UserId,
    string DisplayName,
    bool EmailConfirmationRequired,
    string VerificationToken
);