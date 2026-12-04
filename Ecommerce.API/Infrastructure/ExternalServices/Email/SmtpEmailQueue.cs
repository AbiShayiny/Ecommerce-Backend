using System.Net;
using System.Net.Mail;
using System.Text;
using System.Threading.Channels;
using Ecommerce_Backend.Application.Services.Interfaces.Email;
using Ecommerce_Backend.Configuration;
using Microsoft.Extensions.Options;

namespace Ecommerce_Backend.Infrastructure.ExternalServices.Email;

public sealed class SmtpEmailQueue(
    IOptions<SmtpEmailOptions> options,
    ILogger<SmtpEmailQueue> logger) : BackgroundService, IEmailSender
{
    private const int QueueCapacity = 100;
    private readonly SmtpEmailOptions _options = options.Value;
    private readonly Channel<EmailMessage> _messages = Channel.CreateBounded<EmailMessage>(
        new BoundedChannelOptions(QueueCapacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false
        });

    public bool IsEnabled => _options.Enabled;

    public Task<bool> SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(IsEnabled && _messages.Writer.TryWrite(message));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var message in _messages.Reader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    await SendSmtpAsync(message, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception)
                {
                    // Never log the message, recipient, link, token, or transport exception details.
                    logger.LogWarning("Queued email delivery failed; sensitive details omitted.");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    private async Task SendSmtpAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        using var mail = new MailMessage
        {
            From = new MailAddress(_options.FromAddress, _options.FromName, Encoding.UTF8),
            Subject = message.Subject,
            Body = message.HtmlBody,
            BodyEncoding = Encoding.UTF8,
            SubjectEncoding = Encoding.UTF8,
            IsBodyHtml = true
        };
        mail.To.Add(new MailAddress(message.ToAddress));
        mail.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(
            message.TextBody, Encoding.UTF8, "text/plain"));

        using var client = new SmtpClient(_options.Host, _options.Port)
        {
            EnableSsl = true,
            UseDefaultCredentials = false,
            Credentials = new NetworkCredential(_options.UserName, _options.Password),
            DeliveryMethod = SmtpDeliveryMethod.Network,
            Timeout = 15000
        };

        await client.SendMailAsync(mail, cancellationToken);
    }
}
