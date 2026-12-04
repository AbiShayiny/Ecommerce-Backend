using System.Runtime.ExceptionServices;
using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Microsoft.Extensions.DependencyInjection;

namespace Ecommerce_Backend.Application.Services.Implementations.Supplier;

public sealed class SupplierRegistrationDocumentCompletionService : ISupplierRegistrationDocumentCompletionService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ISupplierRegistrationOperationLock _operationLock;

    public SupplierRegistrationDocumentCompletionService(
        IServiceScopeFactory scopeFactory,
        ISupplierRegistrationOperationLock operationLock)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(operationLock);
        _scopeFactory = scopeFactory;
        _operationLock = operationLock;
    }

    public async Task<SupplierRegistrationDocumentCompletionResult> CompleteAsync(
        Guid operationId, SupplierIdentityDocumentType documentType,
        string originalExtension, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var extension = originalExtension.Trim().ToLowerInvariant();
        if (operationId == Guid.Empty
            || documentType is not (SupplierIdentityDocumentType.NicFront or SupplierIdentityDocumentType.NicBack)
            || extension is not (".jpg" or ".jpeg" or ".png"))
        {
            return Result(SupplierRegistrationDocumentCompletionOutcome.InvalidRequest);
        }

        var operationLock = await _operationLock.TryAcquireAsync(operationId, cancellationToken);
        if (operationLock is null)
        {
            return Result(SupplierRegistrationDocumentCompletionOutcome.Busy);
        }

        Exception? primaryFailure = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (operationLock.Token.OperationId != operationId || !_operationLock.IsCurrentOwner(operationLock.Token))
            {
                throw new InvalidOperationException("Valid operation lock ownership is required.");
            }

            // Await the fresh-scope core before this invocation releases its owning lease.
            return await CompleteCoreAsync(operationId, documentType, extension, cancellationToken);
        }
        catch (Exception failure)
        {
            primaryFailure = failure;
            throw;
        }
        finally
        {
            await SupplierDocumentExceptionPreservation.CleanupAsync(primaryFailure, operationLock.DisposeAsync);
        }
    }

    public async Task<SupplierRegistrationDocumentCompletionResult> CompleteUnderLockAsync(
        SupplierRegistrationOperationLockToken ownershipToken,
        SupplierIdentityDocumentType documentType,
        string originalExtension,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(ownershipToken);
        var operationId = ownershipToken.OperationId;
        if (operationId == Guid.Empty || !_operationLock.IsCurrentOwner(ownershipToken))
        {
            throw new InvalidOperationException("Valid operation lock ownership is required.");
        }

        // The owner retains and disposes the lease; this invocation only borrows its token.
        return await CompleteCoreAsync(operationId, documentType, originalExtension, cancellationToken);
    }

    private async Task<SupplierRegistrationDocumentCompletionResult> CompleteCoreAsync(
        Guid operationId, SupplierIdentityDocumentType documentType,
        string originalExtension, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var scope = _scopeFactory.CreateAsyncScope();
        Exception? primaryFailure = null;
        try
        {
            var repository = scope.ServiceProvider.GetRequiredService<ISupplierRegistrationOperationRepository>();
            var validator = scope.ServiceProvider.GetRequiredService<ISupplierIdentityDocumentContentValidator>();
            return await CompleteInScopeAsync(repository, validator, operationId, documentType,
                originalExtension, cancellationToken, tracked: false);
        }
        catch (Exception failure)
        {
            primaryFailure = failure;
            throw;
        }
        finally
        {
            await SupplierDocumentExceptionPreservation.CleanupAsync(primaryFailure, scope.DisposeAsync);
        }
    }

    private static async Task<SupplierRegistrationDocumentCompletionResult> CompleteInScopeAsync(
        ISupplierRegistrationOperationRepository repository,
        ISupplierIdentityDocumentContentValidator validator,
        Guid operationId, SupplierIdentityDocumentType documentType,
        string originalExtension, CancellationToken cancellationToken, bool tracked)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var extension = originalExtension.Trim().ToLowerInvariant();
        if (operationId == Guid.Empty
            || documentType is not (SupplierIdentityDocumentType.NicFront or SupplierIdentityDocumentType.NicBack)
            || extension is not (".jpg" or ".jpeg" or ".png"))
        {
            return Result(SupplierRegistrationDocumentCompletionOutcome.InvalidRequest);
        }

        var operation = tracked
            ? await repository.GetTrackedByIdAsync(operationId, cancellationToken)
            : await repository.GetByIdAsync(operationId, cancellationToken);
        if (operation is null)
        {
            return Result(SupplierRegistrationDocumentCompletionOutcome.OperationNotFound);
        }

        if (operation.Id != operationId)
        {
            throw new InvalidOperationException("The repository returned an inconsistent operation identity.");
        }

        if (operation.Status is not (SupplierRegistrationOperationStatus.InProgress or SupplierRegistrationOperationStatus.Committed))
        {
            return Result(SupplierRegistrationDocumentCompletionOutcome.InvalidOperationState);
        }

        var reservations = tracked
            ? await repository.GetTrackedDocumentsByOperationIdAsync(operationId, cancellationToken)
            : await repository.GetDocumentsByOperationIdAsync(operationId, cancellationToken);
        var document = reservations.SingleOrDefault(reservation =>
            reservation.OperationId == operationId && reservation.DocumentType == documentType);
        if (document is null)
        {
            return Result(SupplierRegistrationDocumentCompletionOutcome.ReservationNotFound);
        }

        var empty = document.ContentLengthBytes is null && document.ContentSha256 is null
            && document.DetectedContentType is null && document.CompletedAtUtc is null;
        var completed = document.ContentLengthBytes is not null && document.ContentSha256 is not null
            && document.DetectedContentType is not null && document.CompletedAtUtc is not null;
        if (completed)
        {
            if (!ValidIdentity(document.ContentLengthBytes!.Value, document.ContentSha256, document.DetectedContentType)
                || document.CompletedAtUtc!.Value.Kind != DateTimeKind.Utc)
            {
                return Result(SupplierRegistrationDocumentCompletionOutcome.IntegrityFailure);
            }
        }
        else if (!empty)
        {
            return Result(SupplierRegistrationDocumentCompletionOutcome.IntegrityFailure);
        }
        else
        {
            if (operation.Status != SupplierRegistrationOperationStatus.InProgress)
            {
                return Result(SupplierRegistrationDocumentCompletionOutcome.IntegrityFailure);
            }

            if (!tracked)
            {
    // Reload and recheck state with tracking only for initial persistence.
    return await CompleteInScopeAsync(repository, validator, operationId, documentType,
        extension, cancellationToken, tracked: true);
            }
        }

        SupplierIdentityDocumentContentValidationResult validation;
        try
        {
            validation = await validator.ValidateAsync(document.StorageKey, extension, cancellationToken);
        }
        catch (FileNotFoundException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Result(SupplierRegistrationDocumentCompletionOutcome.ContentUnavailable);
        }
        catch (DirectoryNotFoundException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Result(SupplierRegistrationDocumentCompletionOutcome.ContentUnavailable);
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (validation.Outcome != SupplierIdentityDocumentContentValidationOutcome.ValidDocument)
        {
            return Result(SupplierRegistrationDocumentCompletionOutcome.InvalidContent);
        }

        if (completed)
        {
            if (!ValidIdentity(validation.ActualByteCount, validation.ContentSha256, validation.DetectedContentType)
                || (extension == ".png") != (validation.DetectedContentType == "image/png")
                || validation.ActualByteCount != document.ContentLengthBytes
                || !string.Equals(validation.ContentSha256, document.ContentSha256, StringComparison.Ordinal)
                || !string.Equals(validation.DetectedContentType, document.DetectedContentType, StringComparison.Ordinal))
            {
                return Result(SupplierRegistrationDocumentCompletionOutcome.IntegrityFailure);
            }

            // Read-only exit: no metadata/activity assignments or persistence on this path.
            return Result(SupplierRegistrationDocumentCompletionOutcome.AlreadyCompletedVerified);
        }

        if (validation.ActualByteCount is <= 0 or > 5_242_880
            || validation.DetectedContentType is not ("image/jpeg" or "image/png")
            || validation.ContentSha256 is not { Length: 64 }
            || validation.ContentSha256.Any(character => character is not (>= '0' and <= '9') and not (>= 'a' and <= 'f'))
            || (extension == ".png") != (validation.DetectedContentType == "image/png"))
        {
            throw new InvalidOperationException("The content validator returned inconsistent successful metadata.");
        }

        var completedAtUtc = DateTime.UtcNow;
        var activityAtUtc = completedAtUtc;
        if (activityAtUtc.Ticks <= operation.LastActivityAtUtc.Ticks)
        {
            if (operation.LastActivityAtUtc.Ticks == DateTime.MaxValue.Ticks)
            {
                throw new InvalidOperationException("The operation activity timestamp cannot be advanced.");
            }

            // SQL Server datetime2 defaults to precision 7, preserving this 100 ns increment.
            activityAtUtc = new DateTime(operation.LastActivityAtUtc.Ticks + 1, DateTimeKind.Utc);
        }

        cancellationToken.ThrowIfCancellationRequested();
        document.ContentLengthBytes = validation.ActualByteCount;
        document.ContentSha256 = validation.ContentSha256;
        document.DetectedContentType = validation.DetectedContentType;
        document.CompletedAtUtc = completedAtUtc;
        // A real parent update includes its original RowVersion in the concurrency predicate.
        operation.LastActivityAtUtc = activityAtUtc;

        cancellationToken.ThrowIfCancellationRequested();
        // One shared-context save atomically persists both updates using normal SQL Server EF transactions.
        // Do not catch/retry save failures or use this tracked state as proof of persistence.
        await repository.SaveChangesAsync(cancellationToken);
        return Result(SupplierRegistrationDocumentCompletionOutcome.Completed);
    }

    private static bool ValidIdentity(long length, string? hash, string? mime)
    {
        return length is > 0 and <= 5_242_880
            && hash is { Length: 64 }
            && hash.All(character => character is (>= '0' and <= '9') or (>= 'a' and <= 'f'))
            && mime is "image/jpeg" or "image/png";
    }

    private static SupplierRegistrationDocumentCompletionResult Result(SupplierRegistrationDocumentCompletionOutcome outcome)
    {
        return new SupplierRegistrationDocumentCompletionResult { Outcome = outcome };
    }
}

internal static class SupplierDocumentExceptionPreservation
{
    // Kept on the original exception so cancellation and concurrency retain their types.
    internal const string CleanupFailuresKey = "SupplierDocument.CleanupFailures";

    internal static async ValueTask CleanupAsync(Exception? primaryFailure, params Func<ValueTask>[] cleanupActions)
    {
        List<Exception>? failures = null;
        foreach (var cleanup in cleanupActions)
        {
            try
            {
                await cleanup();
            }
            catch (Exception failure)
            {
                (failures ??= new List<Exception>()).Add(failure);
            }
        }

        if (failures is null)
        {
            return;
        }

        var propagatedFailure = primaryFailure ?? failures[0];
        var firstSecondary = primaryFailure is null ? 1 : 0;
        if (firstSecondary < failures.Count)
        {
            var secondaryFailures = GetCleanupFailures(propagatedFailure);
            for (var index = firstSecondary; index < failures.Count; index++)
            {
                var failure = failures[index];
                if (!ReferenceEquals(failure, propagatedFailure)
                    && !secondaryFailures.Any(existing => ReferenceEquals(existing, failure)))
                {
                    secondaryFailures.Add(failure);
                }
            }
        }

        if (primaryFailure is null)
        {
            ExceptionDispatchInfo.Capture(propagatedFailure).Throw();
        }
        // Otherwise the caller's pending `throw;` propagates the original failure.
    }

    private static List<Exception> GetCleanupFailures(Exception failure)
    {
        var data = failure.Data;
        if (data[CleanupFailuresKey] is List<Exception> existing)
        {
            return existing;
        }

        if (!data.Contains(CleanupFailuresKey))
        {
            var created = new List<Exception>();
            data[CleanupFailuresKey] = created;
            return created;
        }

        const string fallbackPrefix = CleanupFailuresKey + ".Fallback.";
        // Search before allocating: an earlier fallback key may have been removed.
        // Reuse the lowest compatible numbered key even if there are gaps.
        List<Exception>? fallback = null;
        var lowestIndex = int.MaxValue;
        foreach (System.Collections.DictionaryEntry entry in data)
        {
            if (entry.Key is string key && key.StartsWith(fallbackPrefix, StringComparison.Ordinal)
                && int.TryParse(key.AsSpan(fallbackPrefix.Length),
                    System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var index)
                && index > 0 && index <= lowestIndex
                && key == fallbackPrefix + index.ToString(System.Globalization.CultureInfo.InvariantCulture)
                && entry.Value is List<Exception> collection)
            {
                lowestIndex = index;
                fallback = collection;
            }
        }
        if (fallback is not null)
        {
            return fallback;
        }

        for (var index = 1; ; index++)
        {
            var key = fallbackPrefix + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!data.Contains(key))
            {
                var created = new List<Exception>();
                data[key] = created;
                return created;
            }
        }
    }
}
