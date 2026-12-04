using Ecommerce_Backend.Application.DTOs.Supplier;

namespace Ecommerce_Backend.Application.Services.Interfaces.Supplier;

public interface ISupplierIdentityDocumentContentValidator
{
    Task<SupplierIdentityDocumentContentValidationResult> ValidateAsync(
        string storageKey, string originalExtension, CancellationToken cancellationToken);

    /// <summary>Validates an existing staged JPEG/PNG by actual content without a client extension hint.</summary>
    Task<SupplierIdentityDocumentContentValidationResult> ValidateStagedContentAsync(
        string storageKey, CancellationToken cancellationToken);

    /// <summary>
    /// Reads from the current position without seeking or closing the caller-owned stream.
    /// The caller remains responsible for disposal. Native decoding and hashing are synchronous;
    /// cancellation is observed immediately before and after those operations.
    /// </summary>
    Task<SupplierIdentityDocumentContentValidationResult> ValidateStreamAsync(
        Stream source, string originalExtension, CancellationToken cancellationToken);
}
