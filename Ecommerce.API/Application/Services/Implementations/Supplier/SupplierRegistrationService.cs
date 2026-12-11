using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Ecommerce_Backend.Domain.Entities.Supplier;
using FluentValidation;

namespace Ecommerce_Backend.Application.Services.Implementations.Supplier;

public sealed class SupplierRegistrationService(
    IValidator<RegisterSupplierRequest> validator,
    ISupplierRegistrationPersistence persistence,
    ISupplierIdentityDocumentStorage storage,
    ISupplierRegistrationDocumentUploadService uploads,
    ISupplierRegistrationDocumentCompletionService completion,
    ISupplierRegistrationOperationLock operationLock) : ISupplierRegistrationService
{
    public async Task<SupplierRegistrationResult> RegisterAsync(
        RegisterSupplierRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        var validation = await validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return new(SupplierRegistrationOutcome.InvalidRequest)
            {
                Errors = validation.Errors.GroupBy(error => error.PropertyName)
                    .ToDictionary(group => group.Key, group => group.Select(error => error.ErrorMessage).ToArray())
            };
        }
        var categories = request.CategoryIds.Distinct().ToArray();
        if (!await persistence.CategoriesEligibleAsync(categories, cancellationToken))
            return new(SupplierRegistrationOutcome.InvalidCategories);

        // This invocation creates and retains its own operation. No client-selected ID/key
        // or resumable public operation endpoint is accepted as authorization.
        var now = DateTime.UtcNow;
        var operation = new SupplierRegistrationOperation
        {
            Id = Guid.NewGuid(), CreatedAtUtc = now, LastActivityAtUtc = now
        };
        var reservations = new[] { SupplierIdentityDocumentType.NicFront, SupplierIdentityDocumentType.NicBack }
            .Select(type => new SupplierRegistrationOperationDocument
            {
                OperationId = operation.Id, DocumentType = type, StorageKey = storage.GenerateStorageKey()
            }).ToArray();
        if (reservations[0].StorageKey == reservations[1].StorageKey)
            throw new InvalidOperationException("Storage keys must be distinct.");

        // Commit reservations before the existing upload/completion services read fresh scopes.
        await persistence.ReserveAsync(operation, reservations, cancellationToken);
        var files = new[] { request.NicFrontDocument, request.NicBackDocument };
        for (var index = 0; index < files.Length; index++)
        {
            var source = files[index].OpenReadStream();
            Exception? primaryFailure = null;
            try
            {
                var uploaded = await uploads.UploadAsync(operation.Id, reservations[index].DocumentType,
                    Path.GetExtension(files[index].FileName), source, cancellationToken);
                if (uploaded.Outcome is not (SupplierRegistrationDocumentUploadOutcome.Completed
                    or SupplierRegistrationDocumentUploadOutcome.AlreadyCompletedVerified))
                    return new(MapUploadFailure(uploaded.Outcome));
            }
            catch (Exception failure) { primaryFailure = failure; throw; }
            finally { await SupplierDocumentExceptionPreservation.CleanupAsync(primaryFailure, source.DisposeAsync); }
        }

        // Upload owns its own lock acquisition; acquire the finalization lease only afterwards.
        var lease = await operationLock.TryAcquireAsync(operation.Id, cancellationToken);
        if (lease is null) return new(SupplierRegistrationOutcome.Busy);
        Exception? finalFailure = null;
        try
        {
            if (lease.Token.OperationId != operation.Id || !operationLock.IsCurrentOwner(lease.Token))
                throw new InvalidOperationException("Valid registration operation ownership is required.");
            for (var index = 0; index < files.Length; index++)
            {
                var verified = await completion.CompleteUnderLockAsync(lease.Token,
                    reservations[index].DocumentType, Path.GetExtension(files[index].FileName), cancellationToken);
                if (verified.Outcome != SupplierRegistrationDocumentCompletionOutcome.AlreadyCompletedVerified)
                    return new(SupplierRegistrationOutcome.ReconciliationRequired);
            }
            cancellationToken.ThrowIfCancellationRequested();
            return await persistence.FinalizeAsync(request, lease.Token, cancellationToken);
        }
        catch (Exception failure) { finalFailure = failure; throw; }
        finally { await SupplierDocumentExceptionPreservation.CleanupAsync(finalFailure, lease.DisposeAsync); }
    }

    private static SupplierRegistrationOutcome MapUploadFailure(SupplierRegistrationDocumentUploadOutcome outcome) => outcome switch
    {
        SupplierRegistrationDocumentUploadOutcome.Busy => SupplierRegistrationOutcome.Busy,
        SupplierRegistrationDocumentUploadOutcome.InvalidContent or SupplierRegistrationDocumentUploadOutcome.InvalidRequest
            => SupplierRegistrationOutcome.InvalidDocuments,
        _ => SupplierRegistrationOutcome.ReconciliationRequired
    };
}
