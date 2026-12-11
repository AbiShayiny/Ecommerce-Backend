using Ecommerce_Backend.Application.Services.Interfaces.Auth;

namespace Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;

/// <summary>Accepts only explicitly synthetic integration credentials; never contacts Google.</summary>
public sealed class SyntheticGoogleIdTokenValidator : IGoogleIdTokenValidator
{
    private const string Prefix = "synthetic-google|";

    public Task<GoogleIdTokenVerificationResult?> VerifyAsync(
        string? credential,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (credential is null || !credential.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return Task.FromResult<GoogleIdTokenVerificationResult?>(null);
        }

        var fields = credential[Prefix.Length..].Split('|');
        if (fields.Length != 4 ||
            string.IsNullOrWhiteSpace(fields[0]) || fields[0].Length > 450 ||
            !fields[1].EndsWith("@integration.test", StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(fields[2]) || fields[2].Length > 256 ||
            string.IsNullOrWhiteSpace(fields[3]) || fields[3].Length > 200)
        {
            return Task.FromResult<GoogleIdTokenVerificationResult?>(null);
        }

        return Task.FromResult<GoogleIdTokenVerificationResult?>(new GoogleIdTokenVerificationResult
        {
            GoogleSubjectId = fields[0],
            VerifiedEmail = fields[1],
            Nonce = fields[2],
            GoogleName = fields[3]
        });
    }
}
