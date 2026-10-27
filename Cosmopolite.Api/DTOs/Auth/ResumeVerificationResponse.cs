namespace Cosmopolite.Api.DTOs.Auth;

public sealed record ResumeVerificationResponse(
    string VerificationToken,
    DateTime ExpiresAtUtc,
    bool EmailConfirmationRequired
);