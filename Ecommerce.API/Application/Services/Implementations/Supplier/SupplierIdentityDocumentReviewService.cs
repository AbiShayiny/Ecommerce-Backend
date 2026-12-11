using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Infrastructure.ExternalServices.FileValidation;
using System.Security.Cryptography;

namespace Ecommerce_Backend.Application.Services.Implementations.Supplier;

public sealed class SupplierIdentityDocumentReviewService : ISupplierIdentityDocumentReviewService
{
    private readonly ISupplierRepository _suppliers;
    private readonly ISupplierIdentityDocumentRepository _documents;
    private readonly ISupplierIdentityDocumentAccessAuditRepository _audits;
    private readonly ISupplierIdentityDocumentStorage _storage;
    private readonly ISupplierIdentityDocumentContentValidator _validator;
    private readonly TimeProvider _timeProvider;

    public SupplierIdentityDocumentReviewService(
        ISupplierRepository suppliers,
        ISupplierIdentityDocumentRepository documents,
        ISupplierIdentityDocumentAccessAuditRepository audits,
        ISupplierIdentityDocumentStorage storage,
        ISupplierIdentityDocumentContentValidator validator,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(suppliers);
        ArgumentNullException.ThrowIfNull(documents);
        ArgumentNullException.ThrowIfNull(audits);
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(validator);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _suppliers = suppliers;
        _documents = documents;
        _audits = audits;
        _storage = storage;
        _validator = validator;
        _timeProvider = timeProvider;
    }

    public async Task<SupplierIdentityDocumentReviewResult> RetrieveAsync(
        int supplierId,
        SupplierIdentityDocumentType documentType,
        Guid authenticatedAdminId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (supplierId <= 0 || authenticatedAdminId == Guid.Empty
            || documentType is not (SupplierIdentityDocumentType.NicFront or SupplierIdentityDocumentType.NicBack))
        {
            return Result(SupplierIdentityDocumentReviewOutcome.NotFound);
        }

        byte[]? sensitiveContent = null;
        try
        {
            if (!await _suppliers.ExistsByIdAsync(supplierId, cancellationToken))
            {
                return Result(SupplierIdentityDocumentReviewOutcome.NotFound);
            }

            var document = await _documents.GetBySupplierAndTypeAsync(
                supplierId, documentType, cancellationToken);
            if (document is null || document.SupplierId != supplierId || document.DocumentType != documentType)
            {
                return Result(SupplierIdentityDocumentReviewOutcome.NotFound);
            }

            if (document.ScanStatus != SupplierIdentityDocumentScanStatus.Passed)
            {
                return Result(SupplierIdentityDocumentReviewOutcome.NotPassed);
            }

            if (!HasTrustedMetadata(document))
            {
                return Result(SupplierIdentityDocumentReviewOutcome.Unsafe);
            }

            var storageState = await _storage.InspectPromotionStateAsync(document.StorageKey, cancellationToken);
            if (storageState != SupplierIdentityDocumentPromotionState.Final)
            {
                return Result(SupplierIdentityDocumentReviewOutcome.Unsafe);
            }

            sensitiveContent = await ReadBoundedAsync(document.StorageKey, cancellationToken);
            if (sensitiveContent is null)
            {
                return Result(SupplierIdentityDocumentReviewOutcome.Unsafe);
            }

            var expectedExtension = document.DetectedContentType == "image/jpeg" ? ".jpg" : ".png";
            await using var validationStream = new MemoryStream(sensitiveContent, writable: false);
            var validation = await _validator.ValidateStreamAsync(
                validationStream, expectedExtension, cancellationToken);
            if (validation.Outcome != SupplierIdentityDocumentContentValidationOutcome.ValidDocument
                || validation.ActualByteCount != document.SizeBytes
                || !string.Equals(validation.ContentSha256, document.ContentSha256, StringComparison.Ordinal)
                || !string.Equals(validation.DetectedContentType, document.DetectedContentType, StringComparison.Ordinal))
            {
                CryptographicOperations.ZeroMemory(sensitiveContent);
                sensitiveContent = null;
                return Result(SupplierIdentityDocumentReviewOutcome.Unsafe);
            }

            try
            {
                await _audits.AppendAsync(new SupplierIdentityDocumentAccessAudit
                {
                    SupplierId = supplierId,
                    DocumentType = documentType,
                    AccessedByAdminId = authenticatedAdminId,
                    AccessedAtUtc = _timeProvider.GetUtcNow().UtcDateTime
                }, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                CryptographicOperations.ZeroMemory(sensitiveContent);
                sensitiveContent = null;
                throw;
            }
            catch (Exception)
            {
                CryptographicOperations.ZeroMemory(sensitiveContent);
                sensitiveContent = null;
                return Result(SupplierIdentityDocumentReviewOutcome.AuditFailure);
            }

            var suffix = documentType == SupplierIdentityDocumentType.NicFront ? "front" : "back";
            var extension = expectedExtension;
            var result = new SupplierIdentityDocumentReviewResult(
                SupplierIdentityDocumentReviewOutcome.Success,
                sensitiveContent,
                document.DetectedContentType,
                $"supplier-nic-{suffix}{extension}");
            sensitiveContent = null;
            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            // Storage keys, filesystem paths, database messages and image decoder details stay private.
            return Result(SupplierIdentityDocumentReviewOutcome.Unsafe);
        }
        finally
        {
            if (sensitiveContent is not null)
            {
                CryptographicOperations.ZeroMemory(sensitiveContent);
            }
        }
    }

    private async Task<byte[]?> ReadBoundedAsync(string storageKey, CancellationToken cancellationToken)
    {
        await using var source = await _storage.OpenReadAsync(storageKey, cancellationToken);
        var buffer = new byte[SupplierIdentityDocumentContentValidator.MaximumFileBytes + 1];
        try
        {
            var count = 0;
            while (count < buffer.Length)
            {
                var read = await source.ReadAsync(buffer.AsMemory(count), cancellationToken);
                if (read == 0)
                {
                    break;
                }

                count += read;
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (count == 0 || count > SupplierIdentityDocumentContentValidator.MaximumFileBytes)
            {
                return null;
            }

            var content = buffer.AsSpan(0, count).ToArray();
            return content;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(buffer);
        }
    }

    private static bool HasTrustedMetadata(SupplierIdentityDocument document)
        => !string.IsNullOrWhiteSpace(document.StorageKey)
            && document.SizeBytes is > 0 and <= SupplierIdentityDocumentContentValidator.MaximumFileBytes
            && document.ContentSha256 is { Length: 64 } hash
            && hash.All(character => character is (>= '0' and <= '9') or (>= 'a' and <= 'f'))
            && document.DetectedContentType is "image/jpeg" or "image/png";

    private static SupplierIdentityDocumentReviewResult Result(SupplierIdentityDocumentReviewOutcome outcome)
        => new(outcome);
}
