namespace Cosmopolite.Api.Services.Email;

public interface IConfirmationEmailSender
{
    Task SendAsync(string email, Guid userId, string code, CancellationToken cancellationToken);
    Task SendRegistrationRecoveryAsync(string email, string token, CancellationToken cancellationToken);
}
