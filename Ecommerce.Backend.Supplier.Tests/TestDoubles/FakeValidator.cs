using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;

namespace Ecommerce.Backend.Supplier.Tests.TestDoubles;

internal sealed class FakeValidator : ISupplierIdentityDocumentContentValidator
{
    internal SupplierIdentityDocumentContentValidationResult Result = new()
    {
        Outcome = SupplierIdentityDocumentContentValidationOutcome.ValidDocument,
        ActualByteCount = 3, DetectedContentType = "image/png", ContentSha256 = new string('a', 64)
    };
    public Task<SupplierIdentityDocumentContentValidationResult> ValidateAsync(string key, string extension, CancellationToken ct) => Task.FromResult(Result);
    public Task<SupplierIdentityDocumentContentValidationResult> ValidateStagedContentAsync(string key, CancellationToken ct) => Task.FromResult(Result);
    public Task<SupplierIdentityDocumentContentValidationResult> ValidateStreamAsync(Stream source, string extension, CancellationToken ct) => Task.FromResult(Result);
}
