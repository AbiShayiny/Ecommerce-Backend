using Ecommerce_Backend.Application.Services.Implementations.Chatbot;
using Ecommerce_Backend.Application.Services.Interfaces.Chatbot;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Infrastructure.ExternalServices.Authentication;
using Ecommerce_Backend.Infrastructure.ExternalServices.Email;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;
namespace Ecommerce.Backend.Supplier.Tests.Unit;
public sealed class ProviderMissingConfigurationTests
{
    [Fact] public void GoogleRequiresAClientIdWithoutContactingProvider() =>
        Assert.Throws<InvalidOperationException>(()=>new GoogleIdTokenValidator(Options.Create(new GoogleAuthOptions())));
    [Fact] public async Task DisabledSmtpDoesNotQueueDelivery()
    {
        var options=new SmtpEmailOptions();
        Assert.True(SmtpEmailOptions.IsValid(options));
        using var sender=new SmtpEmailQueue(Options.Create(options),NullLogger<SmtpEmailQueue>.Instance);
        Assert.False(sender.IsEnabled); Assert.False(await sender.SendAsync(null!));
        Assert.False(SmtpEmailOptions.IsValid(new SmtpEmailOptions { Enabled=true }));
    }
    [Fact] public void UnconfiguredAssistantFailsClosed()
    {
        var provider=new UnconfiguredAssistantAiProvider(); Assert.False(provider.IsConfigured);
        Assert.Throws<AssistantAiProviderUnavailableException>(()=>{ _=provider.GenerateAsync(null!,CancellationToken.None); });
    }
}
