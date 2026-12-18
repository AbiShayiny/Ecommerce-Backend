using System.Net;
using System.Net.Mail;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Microsoft.Extensions.Options;

namespace Ecommerce_Backend.Infrastructure.ExternalServices.Email;

public sealed class SmtpEmailSender(IOptions<EmailOptions> options) : IEmailSender
{
    public async Task SendAsync(
        string recipient,
        string subject,
        string textBody,
        string htmlBody,
        CancellationToken cancellationToken = default)
    {
        var settings = options.Value;
        if (!settings.IsConfigured)
        {
            throw new EmailDeliveryUnavailableException(
                "Configure Email:Host, Email:Port, Email:Username, Email:Password, and Email:From.");
        }

        using var message = new MailMessage
        {
            From = new MailAddress(settings.From),
            Subject = subject,
            Body = textBody,
            IsBodyHtml = false
        };
        message.To.Add(new MailAddress(recipient));
        message.AlternateViews.Add(
            AlternateView.CreateAlternateViewFromString(htmlBody, null, "text/html"));

        using var client = new SmtpClient(settings.Host, settings.Port)
        {
            EnableSsl = settings.EnableSsl,
            Credentials = new NetworkCredential(settings.Username, settings.Password)
        };
        await client.SendMailAsync(message, cancellationToken);
    }
}

public sealed class EmailDeliveryUnavailableException(string message) : InvalidOperationException(message);
