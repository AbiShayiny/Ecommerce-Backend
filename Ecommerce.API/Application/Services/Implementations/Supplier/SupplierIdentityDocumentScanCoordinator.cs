using System.Security.Cryptography;
using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Infrastructure.ExternalServices.FileValidation;

namespace Ecommerce_Backend.Application.Services.Implementations.Supplier;

public sealed class SupplierIdentityDocumentScanCoordinator : ISupplierIdentityDocumentScanCoordinator
{
    private readonly ISupplierIdentityDocumentScanJobRepository _scanJobs;
    private readonly ISupplierIdentityDocumentRepository _documents;
    private readonly ISupplierIdentityDocumentStorage _storage;
    private readonly ISupplierIdentityDocumentContentValidator _contentValidator;
    private readonly ISupplierDocumentMalwareScanner _malwareScanner;
    private readonly TimeProvider _timeProvider;

    public SupplierIdentityDocumentScanCoordinator(
        ISupplierIdentityDocumentScanJobRepository scanJobs,
        ISupplierIdentityDocumentRepository documents,
        ISupplierIdentityDocumentStorage storage,
        ISupplierIdentityDocumentContentValidator contentValidator,
        ISupplierDocumentMalwareScanner malwareScanner,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(scanJobs);
        ArgumentNullException.ThrowIfNull(documents);
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(contentValidator);
        ArgumentNullException.ThrowIfNull(malwareScanner);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _scanJobs = scanJobs;
        _documents = documents;
        _storage = storage;
        _contentValidator = contentValidator;
        _malwareScanner = malwareScanner;
        _timeProvider = timeProvider;
    }

    public async Task<SupplierIdentityDocumentScanCoordinatorResult> ProcessAsync(
        SupplierIdentityDocumentScanJobLease lease,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        cancellationToken.ThrowIfCancellationRequested();
        if (lease.ScanJobId <= 0 || lease.SupplierIdentityDocumentId <= 0 || lease.LeaseId == Guid.Empty)
        {
            return Result(SupplierIdentityDocumentScanCoordinatorOutcome.LeaseLost);
        }

        try
        {
            return await ProcessCoreAsync(lease, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            // Never return storage paths, database messages, scanner text or document metadata.
            return Result(SupplierIdentityDocumentScanCoordinatorOutcome.PersistenceFailure);
        }
    }

    private async Task<SupplierIdentityDocumentScanCoordinatorResult> ProcessCoreAsync(
        SupplierIdentityDocumentScanJobLease lease,
        CancellationToken cancellationToken)
    {
        var nowUtc = UtcNow();
        if (!await _scanJobs.OwnsActiveLeaseAsync(
                lease.ScanJobId,
                lease.SupplierIdentityDocumentId,
                lease.LeaseId,
                nowUtc,
                cancellationToken))
        {
            return Result(SupplierIdentityDocumentScanCoordinatorOutcome.LeaseLost);
        }

        var document = await _documents.GetByIdAsync(lease.SupplierIdentityDocumentId, cancellationToken);
        if (document is null)
        {
            return Result(SupplierIdentityDocumentScanCoordinatorOutcome.DocumentNotFound);
        }

        if (document.Id != lease.SupplierIdentityDocumentId)
        {
            return Result(SupplierIdentityDocumentScanCoordinatorOutcome.DocumentNotFound);
        }

        if (document.ScanStatus != SupplierIdentityDocumentScanStatus.Pending)
        {
            return Result(SupplierIdentityDocumentScanCoordinatorOutcome.ManualReview);
        }

        if (!HasTrustedMetadata(document))
        {
            return await FailDocumentAsync(
                lease,
                document,
                SupplierIdentityDocumentScanJobFailureCode.DocumentIntegrityMismatch,
                cancellationToken);
        }

        SupplierIdentityDocumentPromotionState storageState;
        try
        {
            storageState = await _storage.InspectPromotionStateAsync(document.StorageKey, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return await PutInManualReviewAsync(
                lease,
                SupplierIdentityDocumentScanJobFailureCode.StorageStateAmbiguous,
                cancellationToken);
        }

        var isStaged = storageState == SupplierIdentityDocumentPromotionState.Staged;
        var isFinal = storageState == SupplierIdentityDocumentPromotionState.Final;
        if (!isStaged && !isFinal)
        {
            return await PutInManualReviewAsync(
                lease,
                SupplierIdentityDocumentScanJobFailureCode.StorageStateAmbiguous,
                cancellationToken);
        }

        var sourceBuffer = new byte[SupplierIdentityDocumentContentValidator.MaximumFileBytes + 1];
        try
        {
            var sourceLength = await ReadSourceAsync(document, isStaged, sourceBuffer, cancellationToken);
            if (sourceLength <= 0 || sourceLength > SupplierIdentityDocumentContentValidator.MaximumFileBytes)
            {
                return await FailDocumentAsync(
                    lease,
                    document,
                    SupplierIdentityDocumentScanJobFailureCode.DocumentIntegrityMismatch,
                    cancellationToken);
            }

            var validation = await ValidateBufferAsync(
                document,
                sourceBuffer,
                sourceLength,
                cancellationToken);
            if (!MatchesTrustedMetadata(document, validation))
            {
                return await FailDocumentAsync(
                    lease,
                    document,
                    SupplierIdentityDocumentScanJobFailureCode.DocumentIntegrityMismatch,
                    cancellationToken);
            }

            SupplierDocumentMalwareScanResult scanResult;
            try
            {
                using var scanStream = new MemoryStream(sourceBuffer, 0, sourceLength, writable: false, publiclyVisible: false);
                scanResult = await _malwareScanner.ScanAsync(scanStream, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                return await RecordFailureAsync(
                    lease,
                    SupplierIdentityDocumentScanJobFailureCode.ScannerUnavailable,
                    transient: true,
                    cancellationToken);
            }

            if (scanResult is null)
            {
                return await RecordFailureAsync(
                    lease,
                    SupplierIdentityDocumentScanJobFailureCode.OtherTransientFailure,
                    transient: true,
                    cancellationToken);
            }

            switch (scanResult.Verdict)
            {
                case SupplierDocumentMalwareScanVerdict.Infected:
                    return await FailDocumentAsync(
                        lease,
                        document,
                        SupplierIdentityDocumentScanJobFailureCode.MalwareDetected,
                        cancellationToken);

                case SupplierDocumentMalwareScanVerdict.Unavailable:
                case SupplierDocumentMalwareScanVerdict.Indeterminate:
                    return await RecordFailureAsync(
                        lease,
                        MapSafeFailureCode(scanResult.FailureCode),
                        transient: true,
                        cancellationToken);

                case SupplierDocumentMalwareScanVerdict.Clean:
                    var finalization = await _scanJobs.FinalizeCleanScanAsync(
                        lease.ScanJobId,
                        document,
                        lease.LeaseId,
                        ct => PromoteAndVerifyFinalAsync(
                            document,
                            sourceBuffer,
                            sourceLength,
                            validation.ContentSha256!,
                            ct),
                        cancellationToken);
                    return await MapFinalizationAsync(lease, finalization, cancellationToken);

                default:
                    return await RecordFailureAsync(
                        lease,
                        SupplierIdentityDocumentScanJobFailureCode.OtherTransientFailure,
                        transient: true,
                        cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return await PutInManualReviewAsync(
                lease,
                SupplierIdentityDocumentScanJobFailureCode.StorageStateAmbiguous,
                cancellationToken);
        }
        finally
        {
            Array.Clear(sourceBuffer);
        }
    }

    private async Task<int> ReadSourceAsync(
        SupplierIdentityDocument document,
        bool staged,
        byte[] buffer,
        CancellationToken cancellationToken)
    {
        await using var source = staged
            ? await _storage.OpenStagedReadAsync(document.StorageKey, cancellationToken)
            : await _storage.OpenReadAsync(document.StorageKey, cancellationToken);
        return await ReadBoundedAsync(source, buffer, cancellationToken);
    }

    private async Task<SupplierIdentityDocumentContentValidationResult> ValidateBufferAsync(
        SupplierIdentityDocument document,
        byte[] buffer,
        int length,
        CancellationToken cancellationToken)
    {
        var extension = document.DetectedContentType == "image/png" ? ".png" : ".jpg";
        using var content = new MemoryStream(buffer, 0, length, writable: false, publiclyVisible: false);
        return await _contentValidator.ValidateStreamAsync(content, extension, cancellationToken);
    }

    private async Task<SupplierIdentityDocumentScanPromotionDecision> PromoteAndVerifyFinalAsync(
        SupplierIdentityDocument document,
        byte[] scannedContent,
        int scannedLength,
        string scannedHash,
        CancellationToken cancellationToken)
    {
        try
        {
            var state = await _storage.InspectPromotionStateAsync(document.StorageKey, cancellationToken);
            if (state == SupplierIdentityDocumentPromotionState.Staged)
            {
                try
                {
                    await _storage.PromoteAsync(document.StorageKey, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception)
                {
                    state = await _storage.InspectPromotionStateAsync(document.StorageKey, cancellationToken);
                    if (state == SupplierIdentityDocumentPromotionState.Staged)
                    {
                        return SupplierIdentityDocumentScanPromotionDecision.PromotionFailed;
                    }

                    if (state != SupplierIdentityDocumentPromotionState.Final)
                    {
                        return SupplierIdentityDocumentScanPromotionDecision.StorageAmbiguous;
                    }
                }

                state = await _storage.InspectPromotionStateAsync(document.StorageKey, cancellationToken);
            }

            if (state != SupplierIdentityDocumentPromotionState.Final)
            {
                return state == SupplierIdentityDocumentPromotionState.Staged
                    ? SupplierIdentityDocumentScanPromotionDecision.PromotionFailed
                    : SupplierIdentityDocumentScanPromotionDecision.StorageAmbiguous;
            }

            var finalBuffer = new byte[SupplierIdentityDocumentContentValidator.MaximumFileBytes + 1];
            try
            {
                int finalLength;
                await using (var finalStream = await _storage.OpenReadAsync(document.StorageKey, cancellationToken))
                {
                    finalLength = await ReadBoundedAsync(finalStream, finalBuffer, cancellationToken);
                }

                if (finalLength <= 0 || finalLength > SupplierIdentityDocumentContentValidator.MaximumFileBytes)
                {
                    return SupplierIdentityDocumentScanPromotionDecision.IntegrityMismatch;
                }

                var finalValidation = await ValidateBufferAsync(document, finalBuffer, finalLength, cancellationToken);
                if (!MatchesTrustedMetadata(document, finalValidation)
                    || !string.Equals(finalValidation.ContentSha256, scannedHash, StringComparison.Ordinal)
                    || finalLength != scannedLength
                    || !CryptographicOperations.FixedTimeEquals(
                        scannedContent.AsSpan(0, scannedLength),
                        finalBuffer.AsSpan(0, finalLength)))
                {
                    return SupplierIdentityDocumentScanPromotionDecision.IntegrityMismatch;
                }

                return SupplierIdentityDocumentScanPromotionDecision.Verified;
            }
            finally
            {
                Array.Clear(finalBuffer);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return SupplierIdentityDocumentScanPromotionDecision.StorageAmbiguous;
        }
    }

    private async Task<int> ReadBoundedAsync(Stream source, byte[] buffer, CancellationToken cancellationToken)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = await source.ReadAsync(buffer.AsMemory(total), cancellationToken);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return total;
    }

    private static bool HasTrustedMetadata(SupplierIdentityDocument document)
        => document.SupplierId > 0
            && document.DocumentType is SupplierIdentityDocumentType.NicFront or SupplierIdentityDocumentType.NicBack
            && document.SizeBytes is > 0 and <= SupplierIdentityDocumentContentValidator.MaximumFileBytes
            && document.ContentSha256 is { Length: 64 } hash
            && hash.All(character => character is (>= '0' and <= '9') or (>= 'a' and <= 'f'))
            && document.DetectedContentType is "image/jpeg" or "image/png"
            && !string.IsNullOrWhiteSpace(document.StorageKey);

    private static bool MatchesTrustedMetadata(
        SupplierIdentityDocument document,
        SupplierIdentityDocumentContentValidationResult validation)
        => validation.Outcome == SupplierIdentityDocumentContentValidationOutcome.ValidDocument
            && validation.ActualByteCount == document.SizeBytes
            && string.Equals(validation.ContentSha256, document.ContentSha256, StringComparison.Ordinal)
            && string.Equals(validation.DetectedContentType, document.DetectedContentType, StringComparison.Ordinal);

    private async Task<SupplierIdentityDocumentScanCoordinatorResult> FailDocumentAsync(
        SupplierIdentityDocumentScanJobLease lease,
        SupplierIdentityDocument document,
        SupplierIdentityDocumentScanJobFailureCode failureCode,
        CancellationToken cancellationToken)
    {
        var outcome = await _scanJobs.FailDocumentAsync(
            lease.ScanJobId,
            document,
            lease.LeaseId,
            failureCode,
            cancellationToken);
        return outcome switch
        {
            SupplierIdentityDocumentScanFinalizationOutcome.DocumentFailed =>
                Result(SupplierIdentityDocumentScanCoordinatorOutcome.DocumentFailed, failureCode),
            SupplierIdentityDocumentScanFinalizationOutcome.LeaseNotOwned =>
                Result(SupplierIdentityDocumentScanCoordinatorOutcome.LeaseLost),
            SupplierIdentityDocumentScanFinalizationOutcome.ConcurrencyConflict =>
                Result(SupplierIdentityDocumentScanCoordinatorOutcome.ConcurrencyConflict),
            SupplierIdentityDocumentScanFinalizationOutcome.NotFound =>
                Result(SupplierIdentityDocumentScanCoordinatorOutcome.DocumentNotFound),
            _ => Result(SupplierIdentityDocumentScanCoordinatorOutcome.PersistenceFailure)
        };
    }

    private async Task<SupplierIdentityDocumentScanCoordinatorResult> PutInManualReviewAsync(
        SupplierIdentityDocumentScanJobLease lease,
        SupplierIdentityDocumentScanJobFailureCode failureCode,
        CancellationToken cancellationToken)
        => await RecordFailureAsync(lease, failureCode, transient: false, cancellationToken);

    private async Task<SupplierIdentityDocumentScanCoordinatorResult> RecordFailureAsync(
        SupplierIdentityDocumentScanJobLease lease,
        SupplierIdentityDocumentScanJobFailureCode failureCode,
        bool transient,
        CancellationToken cancellationToken)
    {
        var outcome = await _scanJobs.RecordFailureAsync(
            lease.ScanJobId,
            lease.LeaseId,
            UtcNow(),
            failureCode,
            transient,
            cancellationToken);
        return outcome switch
        {
            SupplierIdentityDocumentScanJobMutationOutcome.Updated =>
                Result(SupplierIdentityDocumentScanCoordinatorOutcome.RetryScheduled, failureCode),
            SupplierIdentityDocumentScanJobMutationOutcome.ManualReview =>
                Result(SupplierIdentityDocumentScanCoordinatorOutcome.ManualReview, failureCode),
            SupplierIdentityDocumentScanJobMutationOutcome.LeaseNotOwned =>
                Result(SupplierIdentityDocumentScanCoordinatorOutcome.LeaseLost),
            SupplierIdentityDocumentScanJobMutationOutcome.ConcurrencyConflict =>
                Result(SupplierIdentityDocumentScanCoordinatorOutcome.ConcurrencyConflict),
            SupplierIdentityDocumentScanJobMutationOutcome.NotFound =>
                Result(SupplierIdentityDocumentScanCoordinatorOutcome.DocumentNotFound),
            _ => Result(SupplierIdentityDocumentScanCoordinatorOutcome.PersistenceFailure)
        };
    }

    private async Task<SupplierIdentityDocumentScanCoordinatorResult> MapFinalizationAsync(
        SupplierIdentityDocumentScanJobLease lease,
        SupplierIdentityDocumentScanFinalizationOutcome outcome,
        CancellationToken cancellationToken)
        => outcome switch
        {
            SupplierIdentityDocumentScanFinalizationOutcome.Completed =>
                Result(SupplierIdentityDocumentScanCoordinatorOutcome.Completed),
            SupplierIdentityDocumentScanFinalizationOutcome.DocumentFailed =>
                Result(SupplierIdentityDocumentScanCoordinatorOutcome.DocumentFailed,
                    SupplierIdentityDocumentScanJobFailureCode.DocumentIntegrityMismatch),
            SupplierIdentityDocumentScanFinalizationOutcome.ManualReview =>
                Result(SupplierIdentityDocumentScanCoordinatorOutcome.ManualReview,
                    SupplierIdentityDocumentScanJobFailureCode.StorageStateAmbiguous),
            SupplierIdentityDocumentScanFinalizationOutcome.PromotionFailed =>
                await RecordFailureAsync(lease,
                    SupplierIdentityDocumentScanJobFailureCode.StoragePromotionFailed,
                    transient: true,
                    cancellationToken),
            SupplierIdentityDocumentScanFinalizationOutcome.LeaseNotOwned =>
                Result(SupplierIdentityDocumentScanCoordinatorOutcome.LeaseLost),
            SupplierIdentityDocumentScanFinalizationOutcome.ConcurrencyConflict =>
                Result(SupplierIdentityDocumentScanCoordinatorOutcome.ConcurrencyConflict),
            SupplierIdentityDocumentScanFinalizationOutcome.NotFound =>
                Result(SupplierIdentityDocumentScanCoordinatorOutcome.DocumentNotFound),
            _ => Result(SupplierIdentityDocumentScanCoordinatorOutcome.PersistenceFailure)
        };

    private static SupplierIdentityDocumentScanJobFailureCode MapSafeFailureCode(string? code)
        => code switch
        {
            "ScannerDisabled" => SupplierIdentityDocumentScanJobFailureCode.ScannerDisabled,
            "ScannerUnavailable" => SupplierIdentityDocumentScanJobFailureCode.ScannerUnavailable,
            "ScannerTimeout" => SupplierIdentityDocumentScanJobFailureCode.ScannerTimeout,
            "ScanTimeout" => SupplierIdentityDocumentScanJobFailureCode.ScanTimeout,
            "ScannerHealthCheckFailed" => SupplierIdentityDocumentScanJobFailureCode.ScannerHealthCheckFailed,
            "SignatureDatabaseStale" => SupplierIdentityDocumentScanJobFailureCode.SignatureDatabaseStale,
            "ScannerVersionInvalid" => SupplierIdentityDocumentScanJobFailureCode.ScannerVersionInvalid,
            "ScannerProtocolInvalid" => SupplierIdentityDocumentScanJobFailureCode.ScannerProtocolInvalid,
            "ScannerResponseInvalid" => SupplierIdentityDocumentScanJobFailureCode.ScannerResponseInvalid,
            "ScannerResultAmbiguous" => SupplierIdentityDocumentScanJobFailureCode.ScannerResultAmbiguous,
            "DocumentUnreadable" => SupplierIdentityDocumentScanJobFailureCode.DocumentUnreadable,
            "DocumentEmpty" => SupplierIdentityDocumentScanJobFailureCode.DocumentEmpty,
            "DocumentTooLarge" => SupplierIdentityDocumentScanJobFailureCode.DocumentTooLarge,
            // Only an explicit Infected verdict may be persisted as MalwareDetected.
            "MalwareDetected" => SupplierIdentityDocumentScanJobFailureCode.ScannerResultAmbiguous,
            _ => SupplierIdentityDocumentScanJobFailureCode.OtherTransientFailure
        };

    private DateTime UtcNow() => _timeProvider.GetUtcNow().UtcDateTime;

    private static SupplierIdentityDocumentScanCoordinatorResult Result(
        SupplierIdentityDocumentScanCoordinatorOutcome outcome,
        SupplierIdentityDocumentScanJobFailureCode? failureCode = null)
        => new() { Outcome = outcome, FailureCode = failureCode };
}
