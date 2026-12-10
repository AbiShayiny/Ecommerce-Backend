using Ecommerce_Backend.Application.Services.Implementations.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class GoogleBuyerSignInGuardTests
{
    [Fact]
    public async Task RejectedCredentialNeverConsumesChallenge()
    {
        var challenge=new Challenge();
        var service=new GoogleBuyerSignInService(new Validator(null),challenge,null!,null!,null!,null!,null!);
        Assert.Null(await service.SignInAsync("synthetic", "synthetic-binding"));
        Assert.Equal(0,challenge.Calls);
    }

    [Fact]
    public async Task RejectedBrowserBindingStopsBeforeAccountOrSessionAccess()
    {
        var challenge=new Challenge();
        var verified=new GoogleIdTokenVerificationResult { GoogleSubjectId="synthetic", VerifiedEmail="synthetic@example.invalid", Nonce="synthetic-nonce" };
        var service=new GoogleBuyerSignInService(new Validator(verified),challenge,null!,null!,null!,null!,null!);
        Assert.Null(await service.SignInAsync("synthetic", "wrong-binding"));
        Assert.Equal(1,challenge.Calls);
        Assert.Equal("synthetic-nonce",challenge.Nonce);
        Assert.Equal("wrong-binding",challenge.Binding);
    }

    private sealed class Validator(GoogleIdTokenVerificationResult? value):IGoogleIdTokenValidator
    { public Task<GoogleIdTokenVerificationResult?> VerifyAsync(string? credential,CancellationToken cancellationToken=default)=>Task.FromResult(value); }
    private sealed class Challenge:IGoogleChallengeService
    {
        public int Calls { get; private set; }
        public string? Nonce { get; private set; }
        public string? Binding { get; private set; }
        public Task<GoogleChallengeCreationResult> CreateAsync(CancellationToken cancellationToken=default)=>throw new NotSupportedException();
        public Task<bool> TryConsumeAsync(string? verifiedNonce,string? browserBindingValue,CancellationToken cancellationToken=default)
        { Calls++;Nonce=verifiedNonce;Binding=browserBindingValue;return Task.FromResult(false); }
    }
}
