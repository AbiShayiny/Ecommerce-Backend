using Ecommerce_Backend.Application.DTOs.Auth;
using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Category;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Application.Validators.Supplier;
using FluentValidation;

namespace Ecommerce_Backend.Application.Services.Implementations.Supplier;

public sealed class SupplierReapplicationService : ISupplierReapplicationService
{
    private readonly IValidator<ReapplySupplierRequest> _validator;
    private readonly ISupplierReapplicationCredentialVerifier _credentials;
    private readonly ISupplierRepository _suppliers;
    private readonly ICategoryEligibilityService _categoryEligibility;
    private readonly ISupplierRegistrationPersistence _registrationPersistence;
    private readonly ISupplierRegistrationDocumentUploadService _uploads;
    private readonly ISupplierRegistrationDocumentCompletionService _completion;
    private readonly ISupplierIdentityDocumentStorage _storage;
    private readonly ISupplierRegistrationOperationLock _operationLock;
    private readonly ISupplierReapplicationPersistence _persistence;
    private readonly TimeProvider _timeProvider;

    public SupplierReapplicationService(
        IValidator<ReapplySupplierRequest> validator,
        ISupplierReapplicationCredentialVerifier credentials,
        ISupplierRepository suppliers,
        ICategoryEligibilityService categoryEligibility,
        ISupplierRegistrationPersistence registrationPersistence,
        ISupplierRegistrationDocumentUploadService uploads,
        ISupplierRegistrationDocumentCompletionService completion,
        ISupplierIdentityDocumentStorage storage,
        ISupplierRegistrationOperationLock operationLock,
        ISupplierReapplicationPersistence persistence,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(validator);
        ArgumentNullException.ThrowIfNull(credentials);
        ArgumentNullException.ThrowIfNull(suppliers);
        ArgumentNullException.ThrowIfNull(categoryEligibility);
        ArgumentNullException.ThrowIfNull(registrationPersistence);
        ArgumentNullException.ThrowIfNull(uploads);
        ArgumentNullException.ThrowIfNull(completion);
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(operationLock);
        ArgumentNullException.ThrowIfNull(persistence);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _validator = validator;
        _credentials = credentials;
        _suppliers = suppliers;
        _categoryEligibility = categoryEligibility;
        _registrationPersistence = registrationPersistence;
        _uploads = uploads;
        _completion = completion;
        _storage = storage;
        _operationLock = operationLock;
        _persistence = persistence;
        _timeProvider = timeProvider;
    }

    public async Task<SupplierReapplicationResult> ReapplyAsync(
        ReapplySupplierRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        var validation = await _validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return new SupplierReapplicationResult(SupplierReapplicationOutcome.InvalidRequest)
            {
                Errors = validation.Errors.GroupBy(error => error.PropertyName)
                    .ToDictionary(group => group.Key, group => group.Select(error => error.ErrorMessage).ToArray())
            };
        }

        try
        {
            var credentialResult = await _credentials.VerifyAsync(
                request.AccountEmail, request.Password, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (credentialResult.Outcome == SupplierReapplicationCredentialOutcome.InvalidCredentials)
            {
                return Result(SupplierReapplicationOutcome.InvalidCredentials);
            }

            if (credentialResult.Outcome is SupplierReapplicationCredentialOutcome.InactiveAccount
                or SupplierReapplicationCredentialOutcome.WrongRole
                || credentialResult.ApplicationUserId is not Guid applicationUserId)
            {
                return Result(SupplierReapplicationOutcome.IneligibleAccount);
            }

            var supplier = await _suppliers.GetByApplicationUserIdAsync(applicationUserId, cancellationToken);
            if (supplier is null)
            {
                return Result(SupplierReapplicationOutcome.IneligibleAccount);
            }

            if (supplier.ApprovalStatus != SupplierApprovalStatus.Rejected
                || string.IsNullOrWhiteSpace(supplier.RejectionReason))
            {
                return Result(SupplierReapplicationOutcome.InvalidStatus);
            }

            var categories = request.CategoryIds.Distinct().ToArray();
            if (!await _categoryEligibility.AreEligibleSubcategoriesAsync(categories, cancellationToken))
            {
                return Result(SupplierReapplicationOutcome.InvalidCategories);
            }

            return await ExecuteReapplicationAsync(supplier.Id, applicationUserId, request, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            // Passwords, rejection text, document metadata, keys and provider details are never exposed.
            return Result(SupplierReapplicationOutcome.Unavailable);
        }
    }

    private async Task<SupplierReapplicationResult> ExecuteReapplicationAsync(
        int supplierId,
        Guid applicationUserId,
        ReapplySupplierRequest request,
        CancellationToken cancellationToken)
    {
        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var operation = new SupplierRegistrationOperation
        {
            Id = Guid.NewGuid(),
            CreatedAtUtc = nowUtc,
            LastActivityAtUtc = nowUtc,
            SupplierId = supplierId
        };
        var suppliedFiles = new (SupplierIdentityDocumentType Type, Microsoft.AspNetCore.Http.IFormFile File)[]
        {
            request.NicFrontDocument is null ? default : (SupplierIdentityDocumentType.NicFront, request.NicFrontDocument),
            request.NicBackDocument is null ? default : (SupplierIdentityDocumentType.NicBack, request.NicBackDocument)
        }.Where(item => item.File is not null).ToArray();
        var reservations = suppliedFiles.Select(item => new SupplierRegistrationOperationDocument
        {
            OperationId = operation.Id,
            DocumentType = item.Type,
            StorageKey = _storage.GenerateStorageKey()
        }).ToArray();
        if (reservations.Select(item => item.StorageKey).Distinct(StringComparer.Ordinal).Count() != reservations.Length)
        {
            throw new InvalidOperationException("Replacement document storage keys must be unique.");
        }

        await _registrationPersistence.ReserveAsync(operation, reservations, cancellationToken);
        for (var index = 0; index < suppliedFiles.Length; index++)
        {
            var source = suppliedFiles[index].File.OpenReadStream();
            Exception? primaryFailure = null;
            try
            {
                var uploaded = await _uploads.UploadAsync(operation.Id, suppliedFiles[index].Type,
                    Path.GetExtension(suppliedFiles[index].File.FileName), source, cancellationToken);
                if (uploaded.Outcome is SupplierRegistrationDocumentUploadOutcome.InvalidContent
                    or SupplierRegistrationDocumentUploadOutcome.InvalidRequest)
                {
                    return Result(SupplierReapplicationOutcome.InvalidDocuments);
                }

                if (uploaded.Outcome is SupplierRegistrationDocumentUploadOutcome.Busy)
                {
                    return Result(SupplierReapplicationOutcome.Busy);
                }

                if (uploaded.Outcome is not (SupplierRegistrationDocumentUploadOutcome.Completed
                    or SupplierRegistrationDocumentUploadOutcome.AlreadyCompletedVerified))
                {
                    return Result(SupplierReapplicationOutcome.Unavailable);
                }
            }
            catch (Exception failure)
            {
                primaryFailure = failure;
                throw;
            }
            finally
            {
                await SupplierDocumentExceptionPreservation.CleanupAsync(primaryFailure, source.DisposeAsync);
            }
        }

        var lease = await _operationLock.TryAcquireAsync(operation.Id, cancellationToken);
        if (lease is null)
        {
            return Result(SupplierReapplicationOutcome.Busy);
        }

        Exception? finalFailure = null;
        try
        {
            if (lease.Token.OperationId != operation.Id || !_operationLock.IsCurrentOwner(lease.Token))
            {
                throw new InvalidOperationException("Valid reapplication operation ownership is required.");
            }

            foreach (var reservation in reservations)
            {
                var supplied = suppliedFiles.Single(file => file.Type == reservation.DocumentType).File;
                var verified = await _completion.CompleteUnderLockAsync(lease.Token,
                    reservation.DocumentType, Path.GetExtension(supplied.FileName), cancellationToken);
                if (verified.Outcome is SupplierRegistrationDocumentCompletionOutcome.InvalidContent
                    or SupplierRegistrationDocumentCompletionOutcome.IntegrityFailure
                    or SupplierRegistrationDocumentCompletionOutcome.InvalidRequest)
                {
                    return Result(SupplierReapplicationOutcome.InvalidDocuments);
                }

                if (verified.Outcome != SupplierRegistrationDocumentCompletionOutcome.AlreadyCompletedVerified)
                {
                    return Result(SupplierReapplicationOutcome.Unavailable);
                }
            }

            var persisted = await _persistence.FinalizeAsync(
                supplierId, applicationUserId, request, operation, lease.Token, cancellationToken);
            return persisted.Outcome switch
            {
                SupplierReapplicationPersistenceOutcome.Accepted when persisted.ReappliedAtUtc is DateTime reappliedAtUtc
                    => new SupplierReapplicationResult(SupplierReapplicationOutcome.Accepted)
                    {
                        Response = new SupplierReapplicationResponse(SupplierApprovalStatus.Pending, reappliedAtUtc)
                    },
                SupplierReapplicationPersistenceOutcome.InvalidCategories => Result(SupplierReapplicationOutcome.InvalidCategories),
                SupplierReapplicationPersistenceOutcome.InvalidDocuments => Result(SupplierReapplicationOutcome.InvalidDocuments),
                SupplierReapplicationPersistenceOutcome.IneligibleAccount => Result(SupplierReapplicationOutcome.IneligibleAccount),
                SupplierReapplicationPersistenceOutcome.InvalidStatus => Result(SupplierReapplicationOutcome.InvalidStatus),
                SupplierReapplicationPersistenceOutcome.Conflict => Result(SupplierReapplicationOutcome.Conflict),
                SupplierReapplicationPersistenceOutcome.Busy => Result(SupplierReapplicationOutcome.Busy),
                _ => Result(SupplierReapplicationOutcome.Unavailable)
            };
        }
        catch (Exception failure)
        {
            finalFailure = failure;
            throw;
        }
        finally
        {
            await SupplierDocumentExceptionPreservation.CleanupAsync(finalFailure, lease.DisposeAsync);
        }
    }

    private static SupplierReapplicationResult Result(SupplierReapplicationOutcome outcome) => new(outcome);
}
