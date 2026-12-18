namespace Ecommerce_Backend.Application.Services.Interfaces.Auth;

public interface IEmailSender
{
    Task SendAsync(
        string recipient,
        string subject,
        string textBody,
        string htmlBody,
        CancellationToken cancellationToken = default);
}
