using System.Collections.Concurrent;
using Ecommerce_Backend.Application.Services.Interfaces.Email;

namespace Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;

public sealed class FakePasswordResetEmailSender : IEmailSender
{
    private readonly ConcurrentQueue<EmailMessage> _messages = new();

    public bool IsEnabled => true;
    public bool FailDelivery { get; set; }
    public IReadOnlyList<EmailMessage> Messages => _messages.ToArray();

    public Task<bool> SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (FailDelivery)
        {
            return Task.FromResult(false);
        }

        _messages.Enqueue(message);
        return Task.FromResult(true);
    }

    public void Clear()
    {
        while (_messages.TryDequeue(out _))
        {
        }
    }
}
