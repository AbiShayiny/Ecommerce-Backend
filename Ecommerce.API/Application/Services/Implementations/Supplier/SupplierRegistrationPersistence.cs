using System.Transactions;
using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Category;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using IsolationLevel = System.Data.IsolationLevel;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce_Backend.Application.Services.Implementations.Supplier;

public sealed class SupplierRegistrationPersistence(IServiceScopeFactory scopeFactory) : ISupplierRegistrationPersistence
{
    public const string UncertainCommitKey = "SupplierRegistration.CommitOutcomeUncertain";

    public Task<bool> CategoriesEligibleAsync(IReadOnlyCollection<int> ids, CancellationToken ct) =>
        InScopeAsync<bool>(provider => provider.GetRequiredService<ICategoryEligibilityService>()
            .AreEligibleSubcategoriesAsync(ids, ct));

    public async Task ReserveAsync(SupplierRegistrationOperation operation,
        IReadOnlyList<SupplierRegistrationOperationDocument> documents, CancellationToken ct)
    {
        await InScopeAsync<int>(async provider =>
        {
            var repository = provider.GetRequiredService<ISupplierRegistrationOperationRepository>();
            await repository.AddAsync(operation, ct);
            await repository.AddDocumentsAsync(documents, ct);
            return await repository.SaveChangesAsync(ct);
        });
    }

    public Task<SupplierRegistrationResult> FinalizeAsync(RegisterSupplierRequest request,
        SupplierRegistrationOperationLockToken token, CancellationToken ct) =>
        InScopeAsync<SupplierRegistrationResult>(async provider =>
        {
            ct.ThrowIfCancellationRequested();
            var operationLock = provider.GetRequiredService<ISupplierRegistrationOperationLock>();
            if (!operationLock.IsCurrentOwner(token))
                throw new InvalidOperationException("Registration finalization requires a live operation lock.");
            var db = provider.GetRequiredService<ApplicationDbContext>();
            EnsureSharedIdentityStore(db, provider.GetRequiredService<IUserStore<ApplicationUser>>());
            if (db.Database.CurrentTransaction is not null || db.Database.GetEnlistedTransaction() is not null
                || System.Transactions.Transaction.Current is not null)
                throw new InvalidOperationException("Registration requires an independent transaction.");

            var users = provider.GetRequiredService<UserManager<ApplicationUser>>();
            var operations = provider.GetRequiredService<ISupplierRegistrationOperationRepository>();
            var categories = request.CategoryIds.Distinct().ToArray();
            var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            return await FinishTransactionAsync(transaction, token.OperationId, async () =>
            {
                var operation = await operations.GetTrackedByIdAsync(token.OperationId, ct);
                var documents = await operations.GetDocumentsByOperationIdAsync(token.OperationId, ct);
                if (!CanFinalizeOperation(operation, token.OperationId, documents))
                    return new(SupplierRegistrationOutcome.ReconciliationRequired);
                var finalizingOperation = operation!;

                // SERIALIZABLE protects selected children/parents through the final commit.
                if (!await provider.GetRequiredService<ICategoryEligibilityService>()
                    .AreEligibleSubcategoriesAsync(categories, ct))
                    return new(SupplierRegistrationOutcome.InvalidCategories);
                var email = request.Email.Trim();
                if (await users.FindByEmailAsync(email) is not null
                    || await db.Set<SupplierEntity>().AnyAsync(s =>
                        s.BusinessRegistrationNumber == request.BusinessRegistrationNumber, ct))
                    return new(SupplierRegistrationOutcome.Conflict);
                ct.ThrowIfCancellationRequested();

                var user = new ApplicationUser
                {
                    Id = Guid.NewGuid(), UserName = email, Email = email,
                    PhoneNumber = request.MobileNumber, IsActive = true
                };
                var created = await users.CreateAsync(user, request.Password);
                ct.ThrowIfCancellationRequested();
                if (!created.Succeeded)
                    return new(created.Errors.Any(error => error.Code is "DuplicateEmail" or "DuplicateUserName")
                        ? SupplierRegistrationOutcome.Conflict : SupplierRegistrationOutcome.InvalidRequest);
                var role = await users.AddToRoleAsync(user, UserRoles.Supplier);
                ct.ThrowIfCancellationRequested();
                if (!role.Succeeded)
                    throw new InvalidOperationException("Supplier role assignment failed.");
                var roles = await users.GetRolesAsync(user);
                ct.ThrowIfCancellationRequested();
                if (roles.Count != 1 || roles[0] != UserRoles.Supplier)
                    throw new InvalidOperationException("Registration must assign exactly the Supplier role.");

                var supplier = MapProfile(request, user.Id);
                await provider.GetRequiredService<ISupplierRepository>().AddAsync(supplier, ct);
                var metadata = MapDocuments(supplier.Id, documents);
                await provider.GetRequiredService<ISupplierIdentityDocumentRepository>().AddRangeAsync(metadata, ct);
                var scanJobs = MapScanJobs(metadata, DateTime.UtcNow);
                await provider.GetRequiredService<ISupplierIdentityDocumentScanJobRepository>()
                    .AddRangeAsync(scanJobs, ct);
                await provider.GetRequiredService<ISupplierCategoryRepository>().AddRangeAsync(categories.Select(id =>
                    new SupplierCategory { SupplierId = supplier.Id, CategoryId = id }).ToArray(), ct);
                finalizingOperation.SupplierId = supplier.Id;
                finalizingOperation.Status = SupplierRegistrationOperationStatus.Committed;
                finalizingOperation.LastActivityAtUtc = AdvanceActivity(finalizingOperation.LastActivityAtUtc);
                await operations.SaveChangesAsync(ct);
                ct.ThrowIfCancellationRequested();
                return new(SupplierRegistrationOutcome.Succeeded);
            }, ct);
        });

    internal static async Task<SupplierRegistrationResult> FinishTransactionAsync(
        IDbContextTransaction transaction, Guid operationId,
        Func<Task<SupplierRegistrationResult>> work, CancellationToken ct)
    {
        Exception? primaryFailure = null;
        var commitAttempted = false;
        var committed = false;
        try
        {
            var result = await work();
            if (result.Outcome != SupplierRegistrationOutcome.Succeeded) return result;
            ct.ThrowIfCancellationRequested();
            commitAttempted = true;
            await transaction.CommitAsync(ct);
            committed = true;
            return result;
        }
        catch (Exception failure)
        {
            primaryFailure = failure;
            // Includes cancellation during commit: rollback cannot prove a lost commit failed.
            if (commitAttempted) failure.Data[UncertainCommitKey] = operationId;
            throw;
        }
        finally
        {
            await SupplierDocumentExceptionPreservation.CleanupAsync(primaryFailure,
                async () =>
                {
                    if (committed) return;
                    try { await transaction.RollbackAsync(CancellationToken.None); }
                    catch (Exception failure)
                    {
                        // A rollback failure also needs investigation, never file deletion.
                        (primaryFailure ?? failure).Data[UncertainCommitKey] = operationId;
                        throw;
                    }
                },
                transaction.DisposeAsync);
        }
    }

    internal static void EnsureSharedIdentityStore(ApplicationDbContext db, IUserStore<ApplicationUser> store)
    {
        // AddEntityFrameworkStores<ApplicationDbContext> supplies this store to UserManager.
        // Reject external/custom/differently scoped stores rather than pretend EF rolls them back.
        if (store is not UserStore<ApplicationUser, IdentityRole<Guid>, ApplicationDbContext, Guid,
                IdentityUserClaim<Guid>, IdentityUserRole<Guid>, IdentityUserLogin<Guid>,
                IdentityUserToken<Guid>, IdentityRoleClaim<Guid>, IdentityUserPasskey<Guid>> efStore
            || !ReferenceEquals(efStore.Context, db))
            throw new InvalidOperationException("Identity and registration must use the same scoped EF context.");
    }

    internal static bool ValidCompletedPair(Guid operationId, IReadOnlyList<SupplierRegistrationOperationDocument> documents) =>
        documents.Count == 2
        && documents.Select(document => document.DocumentType).OrderBy(type => type)
            .SequenceEqual(new[] { SupplierIdentityDocumentType.NicFront, SupplierIdentityDocumentType.NicBack })
        && documents.Select(document => document.StorageKey).Distinct(StringComparer.Ordinal).Count() == 2
        && documents.All(document => document.OperationId == operationId
            && !string.IsNullOrWhiteSpace(document.StorageKey)
            && document.ContentLengthBytes is > 0 and <= 5_242_880
            && document.ContentSha256 is { Length: 64 } hash
            && hash.All(character => character is (>= '0' and <= '9') or (>= 'a' and <= 'f'))
            && document.DetectedContentType is "image/jpeg" or "image/png"
            && document.CompletedAtUtc is { Kind: DateTimeKind.Utc });

    internal static bool CanFinalizeOperation(
        SupplierRegistrationOperation? operation,
        Guid operationId,
        IReadOnlyList<SupplierRegistrationOperationDocument> documents)
        => operation is not null
            && operation.Id == operationId
            && operation.Status == SupplierRegistrationOperationStatus.InProgress
            && operation.SupplierId is null
            && ValidCompletedPair(operationId, documents);

    internal static SupplierEntity MapProfile(RegisterSupplierRequest request, Guid userId) => new()
    {
        ApplicationUserId = userId, BusinessName = request.BusinessName, OwnerContactName = request.FullName,
        Phone = request.ContactNumber, District = request.District, CompanyDescription = request.BusinessDescription,
        BusinessRegistrationNumber = request.BusinessRegistrationNumber, BusinessType = request.BusinessType,
        BusinessOfficialMail = request.BusinessOfficialMail, BusinessAddress = request.BusinessAddress,
        CityOrTown = request.CityOrTown, OwnerResidentialAddress = request.ResidentialAddress,
        OwnerNicNumber = request.NICNumber, OwnerMobileNumber = request.MobileNumber
    };

    internal static SupplierIdentityDocument[] MapDocuments(int supplierId,
        IReadOnlyList<SupplierRegistrationOperationDocument> documents) => documents.Select(document =>
        new SupplierIdentityDocument
        {
            SupplierId = supplierId, DocumentType = document.DocumentType,
            StorageKey = document.StorageKey, DetectedContentType = document.DetectedContentType!,
            SizeBytes = document.ContentLengthBytes!.Value, UploadedAtUtc = document.CompletedAtUtc!.Value,
            ContentSha256 = document.ContentSha256
            // ScanStatus remains Pending. Staged bytes are not promoted or deleted.
        }).ToArray();

    internal static SupplierIdentityDocumentScanJob[] MapScanJobs(
        IReadOnlyList<SupplierIdentityDocument> documents,
        DateTime nextAttemptAtUtc)
    {
        ArgumentNullException.ThrowIfNull(documents);
        if (nextAttemptAtUtc.Kind != DateTimeKind.Utc)
            throw new ArgumentException("Scan-job scheduling timestamps must be UTC.", nameof(nextAttemptAtUtc));
        if (documents.Count != 2
            || documents.Select(document => document.DocumentType).OrderBy(type => type)
                .SequenceEqual(new[] { SupplierIdentityDocumentType.NicFront, SupplierIdentityDocumentType.NicBack }) is false)
            throw new ArgumentException("Both completed NIC document records are required.", nameof(documents));

        return documents.Select(document => new SupplierIdentityDocumentScanJob
        {
            SupplierIdentityDocumentId = document.Id,
            SupplierIdentityDocument = document,
            NextAttemptAtUtc = nextAttemptAtUtc
        }).ToArray();
    }

    private static DateTime AdvanceActivity(DateTime current) =>
        new(Math.Max(DateTime.UtcNow.Ticks, checked(current.Ticks + 1)), DateTimeKind.Utc);

    private async Task<T> InScopeAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        var scope = scopeFactory.CreateAsyncScope();
        Exception? primaryFailure = null;
        try { return await action(scope.ServiceProvider); }
        catch (Exception failure) { primaryFailure = failure; throw; }
        finally { await SupplierDocumentExceptionPreservation.CleanupAsync(primaryFailure, scope.DisposeAsync); }
    }
}
