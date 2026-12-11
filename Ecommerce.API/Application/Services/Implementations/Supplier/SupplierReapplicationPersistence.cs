using System.Data;
using System.Security.Cryptography;
using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Category;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Ecommerce_Backend.Infrastructure.ExternalServices.FileValidation;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce_Backend.Application.Services.Implementations.Supplier;

public sealed class SupplierReapplicationPersistence : ISupplierReapplicationPersistence
{
    public const string UncertainCommitKey = "SupplierReapplication.CommitOutcomeUncertain";
    private const int MaximumDocumentBytes = SupplierIdentityDocumentContentValidator.MaximumFileBytes;

    private readonly ApplicationDbContext _db;
    private readonly UserManager<ApplicationUser> _users;
    private readonly IUserStore<ApplicationUser> _userStore;
    private readonly ICategoryEligibilityService _categoryEligibility;
    private readonly ISupplierIdentityDocumentStorage _storage;
    private readonly ISupplierIdentityDocumentContentValidator _contentValidator;
    private readonly ISupplierRegistrationOperationLock _operationLock;
    private readonly TimeProvider _timeProvider;

    public SupplierReapplicationPersistence(
        ApplicationDbContext db,
        UserManager<ApplicationUser> users,
        IUserStore<ApplicationUser> userStore,
        ICategoryEligibilityService categoryEligibility,
        ISupplierIdentityDocumentStorage storage,
        ISupplierIdentityDocumentContentValidator contentValidator,
        ISupplierRegistrationOperationLock operationLock,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(users);
        ArgumentNullException.ThrowIfNull(userStore);
        ArgumentNullException.ThrowIfNull(categoryEligibility);
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(contentValidator);
        ArgumentNullException.ThrowIfNull(operationLock);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _db = db;
        _users = users;
        _userStore = userStore;
        _categoryEligibility = categoryEligibility;
        _storage = storage;
        _contentValidator = contentValidator;
        _operationLock = operationLock;
        _timeProvider = timeProvider;
    }

    public async Task<SupplierReapplicationPersistenceResult> FinalizeAsync(
        int supplierId,
        Guid applicationUserId,
        ReapplySupplierRequest request,
        SupplierRegistrationOperation operation,
        SupplierRegistrationOperationLockToken ownershipToken,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(ownershipToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (supplierId <= 0 || applicationUserId == Guid.Empty
            || ownershipToken.OperationId != operation.Id || !_operationLock.IsCurrentOwner(ownershipToken))
        {
            return Persistence(SupplierReapplicationPersistenceOutcome.Busy);
        }

        SupplierRegistrationPersistence.EnsureSharedIdentityStore(_db, _userStore);
        IDbContextTransaction? transaction = null;
        var commitAttempted = false;
        var committed = false;
        Exception? primaryFailure = null;
        try
        {
            transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            var result = await ReapplyInsideTransactionAsync(
                supplierId, applicationUserId, request, operation.Id, ownershipToken, cancellationToken);
            if (result.Outcome != SupplierReapplicationPersistenceOutcome.Accepted)
            {
                return result;
            }

            cancellationToken.ThrowIfCancellationRequested();
            commitAttempted = true;
            await transaction.CommitAsync(cancellationToken);
            committed = true;
            return result;
        }
        catch (DbUpdateConcurrencyException)
        {
            return Persistence(SupplierReapplicationPersistenceOutcome.Conflict);
        }
        catch (DbUpdateException failure) when (IsUniqueConstraintConflict(failure))
        {
            return Persistence(SupplierReapplicationPersistenceOutcome.Conflict);
        }
        catch (Exception failure)
        {
            primaryFailure = failure;
            if (commitAttempted)
            {
                failure.Data[UncertainCommitKey] = operation.Id;
            }

            throw;
        }
        finally
        {
            if (transaction is not null)
            {
                await SupplierDocumentExceptionPreservation.CleanupAsync(primaryFailure,
                    async () =>
                    {
                        if (committed)
                        {
                            return;
                        }

                        try
                        {
                            await transaction.RollbackAsync(CancellationToken.None);
                        }
                        catch (Exception rollbackFailure)
                        {
                            if (commitAttempted)
                            {
                                (primaryFailure ?? rollbackFailure).Data[UncertainCommitKey] = operation.Id;
                            }

                            throw;
                        }
                    },
                    transaction.DisposeAsync);
            }
        }
    }

    private async Task<SupplierReapplicationPersistenceResult> ReapplyInsideTransactionAsync(
        int supplierId,
        Guid applicationUserId,
        ReapplySupplierRequest request,
        Guid operationId,
        SupplierRegistrationOperationLockToken ownershipToken,
        CancellationToken cancellationToken)
    {
        if (!_operationLock.IsCurrentOwner(ownershipToken))
        {
            return Persistence(SupplierReapplicationPersistenceOutcome.Busy);
        }

        var supplier = await _db.Set<SupplierEntity>()
            .FromSqlInterpolated($"SELECT * FROM [dbo].[Suppliers] WITH (UPDLOCK, HOLDLOCK, ROWLOCK) WHERE [Id] = {supplierId}")
            .AsTracking()
            .SingleOrDefaultAsync(cancellationToken);
        if (supplier is null || supplier.ApplicationUserId != applicationUserId)
        {
            return Persistence(SupplierReapplicationPersistenceOutcome.IneligibleAccount);
        }

        var operation = await _db.Set<SupplierRegistrationOperation>().AsTracking()
            .SingleOrDefaultAsync(row => row.Id == operationId, cancellationToken);
        if (operation is null || operation.Status != SupplierRegistrationOperationStatus.InProgress
            || operation.SupplierId != supplierId)
        {
            return Persistence(SupplierReapplicationPersistenceOutcome.Conflict);
        }

        var user = await _users.FindByIdAsync(applicationUserId.ToString("D"));
        cancellationToken.ThrowIfCancellationRequested();
        if (user is null || !user.IsActive)
        {
            return Persistence(SupplierReapplicationPersistenceOutcome.IneligibleAccount);
        }

        var roles = await _users.GetRolesAsync(user);
        cancellationToken.ThrowIfCancellationRequested();
        if (roles.Count != 1 || !string.Equals(roles[0], UserRoles.Supplier, StringComparison.Ordinal))
        {
            return Persistence(SupplierReapplicationPersistenceOutcome.IneligibleAccount);
        }

        if (supplier.ApprovalStatus != SupplierApprovalStatus.Rejected
            || string.IsNullOrWhiteSpace(supplier.RejectionReason))
        {
            return Persistence(SupplierReapplicationPersistenceOutcome.InvalidStatus);
        }

        var categoryIds = request.CategoryIds.Distinct().ToArray();
        if (!await _categoryEligibility.AreEligibleSubcategoriesAsync(categoryIds, cancellationToken))
        {
            return Persistence(SupplierReapplicationPersistenceOutcome.InvalidCategories);
        }

        if (await _db.Set<SupplierEntity>().AsNoTracking().AnyAsync(candidate =>
                candidate.Id != supplier.Id
                && candidate.BusinessRegistrationNumber == request.BusinessRegistrationNumber,
                cancellationToken))
        {
            return Persistence(SupplierReapplicationPersistenceOutcome.Conflict);
        }

        var operationDocuments = await _db.Set<SupplierRegistrationOperationDocument>().AsTracking()
            .Where(document => document.OperationId == operationId)
            .ToListAsync(cancellationToken);
        var replacements = operationDocuments.ToDictionary(document => document.DocumentType);
        var requestedTypes = new[]
        {
            request.NicFrontDocument is null ? (SupplierIdentityDocumentType?)null : SupplierIdentityDocumentType.NicFront,
            request.NicBackDocument is null ? (SupplierIdentityDocumentType?)null : SupplierIdentityDocumentType.NicBack
        }.Where(type => type.HasValue).Select(type => type!.Value).ToHashSet();
        if (replacements.Count != requestedTypes.Count || replacements.Keys.Any(type => !requestedTypes.Contains(type))
            || replacements.Values.Any(document => !IsCompletedReplacement(operationId, document)))
        {
            return Persistence(SupplierReapplicationPersistenceOutcome.InvalidDocuments);
        }

        // Match the coordinator's job-then-document lock order. A worker that already
        // owns an active finalization finishes first; otherwise resetting the job below
        // invalidates its lease before the new document metadata can commit.
        var scanJobs = await _db.Set<SupplierIdentityDocumentScanJob>().FromSqlInterpolated($"""
            SELECT [job].*
            FROM [dbo].[SupplierIdentityDocumentScanJob] AS [job] WITH (UPDLOCK, HOLDLOCK, ROWLOCK)
            WHERE [job].[SupplierIdentityDocumentId] IN
                (SELECT [document].[Id] FROM [dbo].[SupplierIdentityDocument] AS [document]
                 WHERE [document].[SupplierId] = {supplierId})
            ORDER BY [job].[Id]
            """).AsTracking().ToListAsync(cancellationToken);
        var documents = await _db.Set<SupplierIdentityDocument>().FromSqlInterpolated($"""
            SELECT * FROM [dbo].[SupplierIdentityDocument] WITH (UPDLOCK, HOLDLOCK, ROWLOCK)
            WHERE [SupplierId] = {supplierId}
            ORDER BY [Id]
            """).AsTracking().ToListAsync(cancellationToken);

        if (documents.Any(document => document.DocumentType is not (SupplierIdentityDocumentType.NicFront or SupplierIdentityDocumentType.NicBack))
            || documents.GroupBy(document => document.DocumentType).Any(group => group.Count() != 1))
        {
            return Persistence(SupplierReapplicationPersistenceOutcome.InvalidDocuments);
        }

        var documentByType = documents.ToDictionary(document => document.DocumentType);
        var jobByDocumentId = scanJobs.ToDictionary(job => job.SupplierIdentityDocumentId);
        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        foreach (var type in new[] { SupplierIdentityDocumentType.NicFront, SupplierIdentityDocumentType.NicBack })
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (replacements.TryGetValue(type, out var replacement))
            {
                if (documentByType.TryGetValue(type, out var oldDocument))
                {
                    jobByDocumentId.TryGetValue(oldDocument.Id, out var oldJob);
                    _db.Set<SupplierIdentityDocumentHistory>().Add(ArchiveDocument(
                        oldDocument, oldJob, operationId, nowUtc));
                    ApplyReplacement(oldDocument, replacement);
                    ResetOrCreateScanJob(oldDocument, oldJob, nowUtc);
                }
                else
                {
                    var newDocument = new SupplierIdentityDocument
                    {
                        SupplierId = supplier.Id,
                        DocumentType = type,
                        StorageKey = replacement.StorageKey,
                        DetectedContentType = replacement.DetectedContentType!,
                        SizeBytes = replacement.ContentLengthBytes!.Value,
                        ContentSha256 = replacement.ContentSha256,
                        UploadedAtUtc = replacement.CompletedAtUtc!.Value,
                        ScanStatus = SupplierIdentityDocumentScanStatus.Pending
                    };
                    _db.Set<SupplierIdentityDocument>().Add(newDocument);
                    _db.Set<SupplierIdentityDocumentScanJob>().Add(new SupplierIdentityDocumentScanJob
                    {
                        SupplierIdentityDocument = newDocument,
                        SupplierIdentityDocumentId = newDocument.Id,
                        NextAttemptAtUtc = nowUtc
                    });
                }
            }
            else if (!documentByType.TryGetValue(type, out var retained)
                || !await IsRetainableAsync(retained, jobByDocumentId.GetValueOrDefault(retained.Id), cancellationToken))
            {
                return Persistence(SupplierReapplicationPersistenceOutcome.InvalidDocuments);
            }
        }

        var previousRejectionReason = supplier.RejectionReason;
        try
        {
            supplier.Reapply();
        }
        catch (InvalidOperationException)
        {
            return Persistence(SupplierReapplicationPersistenceOutcome.InvalidStatus);
        }

        supplier.BusinessName = request.BusinessName;
        supplier.BusinessRegistrationNumber = request.BusinessRegistrationNumber;
        supplier.Phone = request.ContactNumber;
        supplier.District = request.District;
        supplier.BusinessType = request.BusinessType;
        supplier.BusinessOfficialMail = request.BusinessOfficialMail;
        supplier.BusinessAddress = request.BusinessAddress;
        supplier.CityOrTown = request.CityOrTown;
        supplier.CompanyDescription = request.BusinessDescription;
        supplier.OwnerContactName = request.FullName;
        supplier.OwnerResidentialAddress = request.ResidentialAddress;
        supplier.OwnerNicNumber = request.NICNumber;
        supplier.OwnerMobileNumber = request.MobileNumber;
        // ApplicationUser.Email, PasswordHash, PhoneNumber, IsActive and Identity roles
        // are deliberately never assigned by this workflow.

        var existingCategories = await _db.Set<SupplierCategory>().AsTracking()
            .Where(category => category.SupplierId == supplier.Id)
            .ToListAsync(cancellationToken);
        _db.Set<SupplierCategory>().RemoveRange(existingCategories);
        foreach (var categoryId in categoryIds)
        {
            _db.Set<SupplierCategory>().Add(new SupplierCategory
            {
                SupplierId = supplier.Id,
                CategoryId = categoryId
            });
        }

        operation.Status = SupplierRegistrationOperationStatus.Committed;
        operation.LastActivityAtUtc = AdvanceActivity(operation.LastActivityAtUtc, nowUtc);
        _db.Set<SupplierReapplicationHistory>().Add(new SupplierReapplicationHistory
        {
            SupplierId = supplier.Id,
            OperationId = operationId,
            PreviousApprovalStatus = SupplierApprovalStatus.Rejected,
            ResultingApprovalStatus = SupplierApprovalStatus.Pending,
            PreviousRejectionReason = previousRejectionReason,
            ReappliedAtUtc = nowUtc
        });

        cancellationToken.ThrowIfCancellationRequested();
        await _db.SaveChangesAsync(cancellationToken);
        return new SupplierReapplicationPersistenceResult(
            SupplierReapplicationPersistenceOutcome.Accepted, nowUtc);
    }

    private async Task<bool> IsRetainableAsync(
        SupplierIdentityDocument document,
        SupplierIdentityDocumentScanJob? job,
        CancellationToken cancellationToken)
    {
        if (!HasTrustedMetadata(document) || job is null)
        {
            return false;
        }

        var state = await _storage.InspectPromotionStateAsync(document.StorageKey, cancellationToken);
        var sourceIsStaged = state == SupplierIdentityDocumentPromotionState.Staged;
        var sourceIsFinal = state == SupplierIdentityDocumentPromotionState.Final;
        if (!sourceIsStaged && !sourceIsFinal)
        {
            return false;
        }

        if (document.ScanStatus == SupplierIdentityDocumentScanStatus.Passed)
        {
            if (!sourceIsFinal || job.Status != SupplierIdentityDocumentScanJobStatus.Completed)
            {
                return false;
            }
        }
        else if (document.ScanStatus != SupplierIdentityDocumentScanStatus.Pending
            || job.Status is not (SupplierIdentityDocumentScanJobStatus.Queued
                or SupplierIdentityDocumentScanJobStatus.RetryScheduled
                or SupplierIdentityDocumentScanJobStatus.Leased))
        {
            return false;
        }

        var fileBuffer = new byte[MaximumDocumentBytes + 1];
        try
        {
            await using var stream = sourceIsStaged
                ? await _storage.OpenStagedReadAsync(document.StorageKey, cancellationToken)
                : await _storage.OpenReadAsync(document.StorageKey, cancellationToken);
            var count = 0;
            while (count < fileBuffer.Length)
            {
                var read = await stream.ReadAsync(fileBuffer.AsMemory(count), cancellationToken);
                if (read == 0)
                {
                    break;
                }

                count += read;
            }

            if (count <= 0 || count > MaximumDocumentBytes)
            {
                return false;
            }

            var extension = document.DetectedContentType == "image/jpeg" ? ".jpg" : ".png";
            using var validationStream = new MemoryStream(fileBuffer, 0, count, writable: false);
            var validation = await _contentValidator.ValidateStreamAsync(
                validationStream, extension, cancellationToken);
            return validation.Outcome == SupplierIdentityDocumentContentValidationOutcome.ValidDocument
                && validation.ActualByteCount == document.SizeBytes
                && string.Equals(validation.ContentSha256, document.ContentSha256, StringComparison.Ordinal)
                && string.Equals(validation.DetectedContentType, document.DetectedContentType, StringComparison.Ordinal);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(fileBuffer);
        }
    }

    private static bool IsCompletedReplacement(Guid operationId, SupplierRegistrationOperationDocument document)
        => document.OperationId == operationId
            && document.DocumentType is SupplierIdentityDocumentType.NicFront or SupplierIdentityDocumentType.NicBack
            && document.StorageKey is { Length: 64 } key
            && key.All(character => character is (>= '0' and <= '9') or (>= 'a' and <= 'f'))
            && document.ContentLengthBytes is > 0 and <= MaximumDocumentBytes
            && document.ContentSha256 is { Length: 64 } hash
            && hash.All(character => character is (>= '0' and <= '9') or (>= 'a' and <= 'f'))
            && document.DetectedContentType is "image/jpeg" or "image/png"
            && document.CompletedAtUtc is { Kind: DateTimeKind.Utc };

    private static bool HasTrustedMetadata(SupplierIdentityDocument document)
        => document.StorageKey is { Length: 64 } key
            && key.All(character => character is (>= '0' and <= '9') or (>= 'a' and <= 'f'))
            && document.SizeBytes is > 0 and <= MaximumDocumentBytes
            && document.ContentSha256 is { Length: 64 } hash
            && hash.All(character => character is (>= '0' and <= '9') or (>= 'a' and <= 'f'))
            && document.DetectedContentType is "image/jpeg" or "image/png";

    private static SupplierIdentityDocumentHistory ArchiveDocument(
        SupplierIdentityDocument document,
        SupplierIdentityDocumentScanJob? job,
        Guid operationId,
        DateTime nowUtc)
        => new()
        {
            SupplierId = document.SupplierId,
            SupplierIdentityDocumentId = document.Id,
            ReapplicationOperationId = operationId,
            DocumentType = document.DocumentType,
            StorageKey = document.StorageKey,
            DetectedContentType = document.DetectedContentType,
            SizeBytes = document.SizeBytes,
            ContentSha256 = document.ContentSha256,
            UploadedAtUtc = document.UploadedAtUtc,
            ScanStatus = document.ScanStatus,
            ScanJobStatus = job?.Status,
            ScanAttemptCount = job?.AttemptCount,
            ScanFailureCode = SafeFailureCode(job?.LastFailureCode),
            SupersededAtUtc = nowUtc
        };

    private static string? SafeFailureCode(string? code)
        => Enum.TryParse<SupplierIdentityDocumentScanJobFailureCode>(code, ignoreCase: false, out var parsed)
            && Enum.IsDefined(parsed) ? parsed.ToString() : null;

    private static void ApplyReplacement(
        SupplierIdentityDocument document,
        SupplierRegistrationOperationDocument replacement)
    {
        document.StorageKey = replacement.StorageKey;
        document.DetectedContentType = replacement.DetectedContentType!;
        document.SizeBytes = replacement.ContentLengthBytes!.Value;
        document.ContentSha256 = replacement.ContentSha256;
        document.UploadedAtUtc = replacement.CompletedAtUtc!.Value;
        document.ScanStatus = SupplierIdentityDocumentScanStatus.Pending;
    }

    private void ResetOrCreateScanJob(
        SupplierIdentityDocument document,
        SupplierIdentityDocumentScanJob? job,
        DateTime nowUtc)
    {
        if (job is null)
        {
            _db.Set<SupplierIdentityDocumentScanJob>().Add(new SupplierIdentityDocumentScanJob
            {
                SupplierIdentityDocument = document,
                SupplierIdentityDocumentId = document.Id,
                NextAttemptAtUtc = nowUtc
            });
            return;
        }

        job.ResetForReplacement(nowUtc);
    }

    private static DateTime AdvanceActivity(DateTime current, DateTime nowUtc)
        => new(Math.Max(nowUtc.Ticks, checked(current.Ticks + 1)), DateTimeKind.Utc);

    private static bool IsUniqueConstraintConflict(DbUpdateException failure)
    {
        for (Exception? current = failure; current is not null; current = current.InnerException)
        {
            if (current is SqlException sql && sql.Number is 2601 or 2627)
            {
                return true;
            }
        }

        return false;
    }

    private static SupplierReapplicationPersistenceResult Persistence(
        SupplierReapplicationPersistenceOutcome outcome) => new(outcome);
}
