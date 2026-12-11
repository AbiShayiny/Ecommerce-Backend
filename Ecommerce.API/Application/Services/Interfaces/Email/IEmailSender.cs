namespace Ecommerce_Backend.Application.Services.Interfaces.Email;

public sealed record EmailMessage(
    string ToAddress,
    string Subject,
    string TextBody,
    string HtmlBody);

public interface IEmailSender
{
    bool IsEnabled { get; }

    /// <summary>Queues a message for delivery and returns false when delivery is unavailable.</summary>
    Task<bool> SendAsync(EmailMessage message, CancellationToken cancellationToken = default);
}
