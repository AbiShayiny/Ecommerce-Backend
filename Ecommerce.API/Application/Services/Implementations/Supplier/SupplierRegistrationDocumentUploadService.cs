using System.Security.Cryptography;
using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Microsoft.Extensions.DependencyInjection;

namespace Ecommerce_Backend.Application.Services.Implementations.Supplier;

public sealed class SupplierRegistrationDocumentUploadService : ISupplierRegistrationDocumentUploadService
{
    private static readonly SemaphoreSlim UploadAdmission = new(initialCount: 2, maxCount: 2);
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ISupplierRegistrationOperationLock _operationLock;

    public SupplierRegistrationDocumentUploadService(
        IServiceScopeFactory scopeFactory, ISupplierRegistrationOperationLock operationLock)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(operationLock);
        _scopeFactory = scopeFactory;
        _operationLock = operationLock;
    }

    public async Task<SupplierRegistrationDocumentUploadResult> UploadAsync(
        Guid operationId, SupplierIdentityDocumentType documentType,
        string originalExtension, Stream source, CancellationToken cancellationToken)
    {
        if (!await UploadAdmission.WaitAsync(0, cancellationToken))
        {
            return Result(SupplierRegistrationDocumentUploadOutcome.Busy);
        }

        SupplierRegistrationOperationLockLease? lease = null;
        byte[]? buffer = null;
        AsyncServiceScope? scope = null;
        Exception? primaryFailure = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var extension = originalExtension?.Trim().ToLowerInvariant();
            if (operationId == Guid.Empty
                || documentType is not (SupplierIdentityDocumentType.NicFront or SupplierIdentityDocumentType.NicBack)
                || extension is not (".jpg" or ".jpeg" or ".png")
                || source is null || !source.CanRead)
            {
                return Result(SupplierRegistrationDocumentUploadOutcome.InvalidRequest);
            }

            lease = await _operationLock.TryAcquireAsync(operationId, cancellationToken);
            if (lease is null)
            {
                return Result(SupplierRegistrationDocumentUploadOutcome.Busy);
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (lease.Token.OperationId != operationId || !_operationLock.IsCurrentOwner(lease.Token))
            {
                throw new InvalidOperationException("Valid operation lock ownership is required.");
            }

            var ownedOperationId = lease.Token.OperationId;
            scope = _scopeFactory.CreateAsyncScope();
            var repository = scope.Value.ServiceProvider.GetRequiredService<ISupplierRegistrationOperationRepository>();
            var storage = scope.Value.ServiceProvider.GetRequiredService<ISupplierIdentityDocumentStorage>();
            var validator = scope.Value.ServiceProvider.GetRequiredService<ISupplierIdentityDocumentContentValidator>();
            var completion = scope.Value.ServiceProvider.GetRequiredService<ISupplierRegistrationDocumentCompletionService>();
            var operation = await repository.GetByIdAsync(ownedOperationId, cancellationToken);
            if (operation is null)
            {
                return Result(SupplierRegistrationDocumentUploadOutcome.OperationNotFound);
            }

            if (operation.Id != ownedOperationId)
            {
                throw new InvalidOperationException("The repository returned an inconsistent operation identity.");
            }

            if (operation.Status != SupplierRegistrationOperationStatus.InProgress)
            {
                return Result(SupplierRegistrationDocumentUploadOutcome.InvalidOperationState);
            }

            var reservations = await repository.GetDocumentsByOperationIdAsync(ownedOperationId, cancellationToken);
            var document = reservations.SingleOrDefault(item =>
                item.OperationId == ownedOperationId && item.DocumentType == documentType);
            if (document is null)
            {
                return Result(SupplierRegistrationDocumentUploadOutcome.ReservationNotFound);
            }

            var empty = document.ContentLengthBytes is null && document.ContentSha256 is null
                && document.DetectedContentType is null && document.CompletedAtUtc is null;
            var completed = document.ContentLengthBytes is not null && document.ContentSha256 is not null
                && document.DetectedContentType is not null && document.CompletedAtUtc is not null;
            if ((!empty && !completed) || (completed &&
                (!ValidIdentity(document.ContentLengthBytes!.Value, document.ContentSha256, document.DetectedContentType)
                 || document.CompletedAtUtc!.Value.Kind != DateTimeKind.Utc)))
            {
                return Result(SupplierRegistrationDocumentUploadOutcome.IntegrityFailure);
            }

            var state = await storage.InspectAsync(document.StorageKey, cancellationToken);
            SupplierIdentityDocumentContentValidationResult? existing = null;
            switch (state)
            {
                case SupplierIdentityDocumentStorageState.PartialOnly:
                case SupplierIdentityDocumentStorageState.Both:
                    return Result(SupplierRegistrationDocumentUploadOutcome.ReconciliationRequired);
                case SupplierIdentityDocumentStorageState.Absent:
                    if (!empty)
                    {
                        return Result(SupplierRegistrationDocumentUploadOutcome.IntegrityFailure);
                    }
                    break;
                case SupplierIdentityDocumentStorageState.StagedOnly:
                    // Existing identity comes from its encoded content, never the incoming extension.
                    existing = await ValidateStagedAsync(validator, document.StorageKey, null, cancellationToken);
                    if (!ValidResult(existing) || (completed && !MatchesMetadata(existing!, document)))
                    {
                        return Result(SupplierRegistrationDocumentUploadOutcome.IntegrityFailure);
                    }
                    break;
                default:
                    throw new InvalidOperationException("Unknown document storage state.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            // Admission bounds captured buffers across scoped instances, not total process/native memory.
            buffer = new byte[5_242_881];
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
            if (count is 0 or > 5_242_880)
            {
                return Result(SupplierRegistrationDocumentUploadOutcome.InvalidContent);
            }

            SupplierIdentityDocumentContentValidationResult incoming;
            using (var input = new MemoryStream(buffer, 0, count, writable: false))
            {
                incoming = await validator.ValidateStreamAsync(input, extension, cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (!ValidResult(incoming) || incoming.ActualByteCount != count
                || (extension == ".png") != (incoming.DetectedContentType == "image/png"))
            {
                return Result(SupplierRegistrationDocumentUploadOutcome.InvalidContent);
            }

            if (state == SupplierIdentityDocumentStorageState.StagedOnly)
            {
                if (!SameIdentity(existing!, incoming))
                {
                    return Result(SupplierRegistrationDocumentUploadOutcome.ContentConflict);
                }
            }
            else
            {
                using (var stagedInput = new MemoryStream(buffer, 0, count, writable: false))
                {
                    await storage.StageAsync(document.StorageKey, stagedInput, cancellationToken);
                }

                existing = await ValidateStagedAsync(validator, document.StorageKey, extension, cancellationToken);
                if (!ValidResult(existing) || !SameIdentity(existing!, incoming))
                {
                    return Result(SupplierRegistrationDocumentUploadOutcome.IntegrityFailure);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            var result = await completion.CompleteUnderLockAsync(lease.Token, documentType, extension, cancellationToken);
            return Result(result.Outcome switch
            {
                SupplierRegistrationDocumentCompletionOutcome.Completed => SupplierRegistrationDocumentUploadOutcome.Completed,
                SupplierRegistrationDocumentCompletionOutcome.AlreadyCompletedVerified => SupplierRegistrationDocumentUploadOutcome.AlreadyCompletedVerified,
                SupplierRegistrationDocumentCompletionOutcome.InvalidRequest => SupplierRegistrationDocumentUploadOutcome.InvalidRequest,
                SupplierRegistrationDocumentCompletionOutcome.OperationNotFound => SupplierRegistrationDocumentUploadOutcome.OperationNotFound,
                SupplierRegistrationDocumentCompletionOutcome.InvalidOperationState => SupplierRegistrationDocumentUploadOutcome.InvalidOperationState,
                SupplierRegistrationDocumentCompletionOutcome.ReservationNotFound => SupplierRegistrationDocumentUploadOutcome.ReservationNotFound,
                SupplierRegistrationDocumentCompletionOutcome.InvalidContent => SupplierRegistrationDocumentUploadOutcome.IntegrityFailure,
                SupplierRegistrationDocumentCompletionOutcome.ContentUnavailable => SupplierRegistrationDocumentUploadOutcome.ReconciliationRequired,
                SupplierRegistrationDocumentCompletionOutcome.IntegrityFailure => SupplierRegistrationDocumentUploadOutcome.IntegrityFailure,
                SupplierRegistrationDocumentCompletionOutcome.Busy => throw new InvalidOperationException("Completion unexpectedly reported lock contention under owned locking."),
                SupplierRegistrationDocumentCompletionOutcome.AlreadyCompleted => throw new InvalidOperationException("Completion did not verify existing content identity."),
                _ => throw new InvalidOperationException("Unknown document completion outcome.")
            });
        }
        catch (Exception failure)
        {
            primaryFailure = failure;
            throw;
        }
        finally
        {
            await SupplierDocumentExceptionPreservation.CleanupAsync(primaryFailure,
                () => scope.HasValue ? scope.Value.DisposeAsync() : ValueTask.CompletedTask,
                () =>
                {
                    if (buffer is not null)
                    {
                        CryptographicOperations.ZeroMemory(buffer);
                    }
                    return ValueTask.CompletedTask;
                },
                () =>
                {
                    UploadAdmission.Release();
                    return ValueTask.CompletedTask;
                },
                () => lease is not null ? lease.DisposeAsync() : ValueTask.CompletedTask);
        }
    }

    private static async Task<SupplierIdentityDocumentContentValidationResult?> ValidateStagedAsync(
        ISupplierIdentityDocumentContentValidator validator, string storageKey,
        string? extension, CancellationToken cancellationToken)
    {
        try
        {
            return extension is null
                ? await validator.ValidateStagedContentAsync(storageKey, cancellationToken)
                : await validator.ValidateAsync(storageKey, extension, cancellationToken);
        }
        catch (FileNotFoundException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return null;
        }
    }

    private static bool ValidIdentity(long length, string? hash, string? mime) =>
        length is > 0 and <= 5_242_880 && hash is { Length: 64 }
        && hash.All(character => character is (>= '0' and <= '9') or (>= 'a' and <= 'f'))
        && mime is "image/jpeg" or "image/png";

    private static bool ValidResult(SupplierIdentityDocumentContentValidationResult? result) =>
        result is not null && result.Outcome == SupplierIdentityDocumentContentValidationOutcome.ValidDocument
        && ValidIdentity(result.ActualByteCount, result.ContentSha256, result.DetectedContentType);

    private static bool SameIdentity(SupplierIdentityDocumentContentValidationResult left,
        SupplierIdentityDocumentContentValidationResult right) =>
        left.ActualByteCount == right.ActualByteCount
        && string.Equals(left.ContentSha256, right.ContentSha256, StringComparison.Ordinal)
        && string.Equals(left.DetectedContentType, right.DetectedContentType, StringComparison.Ordinal);

    private static bool MatchesMetadata(SupplierIdentityDocumentContentValidationResult result,
        SupplierRegistrationOperationDocument document) =>
        result.ActualByteCount == document.ContentLengthBytes
        && string.Equals(result.ContentSha256, document.ContentSha256, StringComparison.Ordinal)
        && string.Equals(result.DetectedContentType, document.DetectedContentType, StringComparison.Ordinal);

    private static SupplierRegistrationDocumentUploadResult Result(SupplierRegistrationDocumentUploadOutcome outcome) =>
        new() { Outcome = outcome };
}
