using System.Security.Claims;
using System.Transactions;
using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Category;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using IsolationLevel = System.Data.IsolationLevel;

namespace Ecommerce_Backend.Application.Services.Implementations.Supplier;

public sealed class SupplierCategoryService : ISupplierCategoryService
{
    private readonly ISupplierIdentityService _identityService;
    private readonly ISupplierEligibilityService _supplierEligibilityService;
    private readonly ICategoryEligibilityService _categoryEligibilityService;
    private readonly ISupplierCategoryRepository _repository;
    private readonly ApplicationDbContext _dbContext;

    public SupplierCategoryService(
        ISupplierIdentityService identityService,
        ISupplierEligibilityService supplierEligibilityService,
        ICategoryEligibilityService categoryEligibilityService,
        ISupplierCategoryRepository repository,
        ApplicationDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(identityService);
        ArgumentNullException.ThrowIfNull(supplierEligibilityService);
        ArgumentNullException.ThrowIfNull(categoryEligibilityService);
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(dbContext);
        _identityService = identityService;
        _supplierEligibilityService = supplierEligibilityService;
        _categoryEligibilityService = categoryEligibilityService;
        _repository = repository;
        _dbContext = dbContext;
    }

    public async Task<IReadOnlyList<int>?> GetSelectedCategoryIdsAsync(
        ClaimsPrincipal principal, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        cancellationToken.ThrowIfCancellationRequested();
        var supplierId = await ResolveAllowedSupplierIdAsync(
            principal, SupplierEligibilityOperation.AccessOwnProfile, cancellationToken);
        if (supplierId is null)
        {
            return null;
        }

        var associations = await _repository.GetBySupplierIdAsync(supplierId.Value, cancellationToken);
        return associations.Select(association => association.CategoryId).ToArray();
    }

    public async Task<SupplierCategoryReplacementResult> ReplaceSelectedCategoryIdsAsync(
        ClaimsPrincipal principal, IReadOnlyCollection<int> categoryIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(categoryIds);
        cancellationToken.ThrowIfCancellationRequested();
        var supplierId = await ResolveAllowedSupplierIdAsync(
            principal, SupplierEligibilityOperation.UpdateOwnProfile, cancellationToken);
        if (supplierId is null)
        {
            return new SupplierCategoryReplacementResult { Outcome = SupplierCategoryReplacementOutcome.AccessDenied };
        }

        var desiredIds = categoryIds.ToHashSet();
        if (desiredIds.Any(id => id <= 0))
        {
            return new SupplierCategoryReplacementResult { Outcome = SupplierCategoryReplacementOutcome.InvalidCategorySelection };
        }

        // This operation owns its commit boundary; it must not join another transaction.
        if (_dbContext.Database.CurrentTransaction is not null ||
            _dbContext.Database.GetEnlistedTransaction() is not null ||
            System.Transactions.Transaction.Current is not null)
        {
            throw new InvalidOperationException("Supplier Category replacement requires an independent transaction boundary.");
        }

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);

        // The scoped eligibility repository uses this context and transaction. No-tracking
        // affects EF tracking, not the SERIALIZABLE locks on child and parent records.
        if (desiredIds.Count != 0 &&
            !await _categoryEligibilityService.AreEligibleSubcategoriesAsync(desiredIds, cancellationToken))
        {
            return new SupplierCategoryReplacementResult { Outcome = SupplierCategoryReplacementOutcome.InvalidCategorySelection };
        }

        var existing = await _repository.GetTrackedBySupplierIdAsync(supplierId.Value, cancellationToken);
        var existingIds = existing.Select(association => association.CategoryId).ToHashSet();
        var removals = existing.Where(association => !desiredIds.Contains(association.CategoryId)).ToArray();
        var additions = desiredIds.Where(id => !existingIds.Contains(id))
            .Select(id => new SupplierCategory { SupplierId = supplierId.Value, CategoryId = id })
            .ToArray();

        cancellationToken.ThrowIfCancellationRequested();
        if (removals.Length != 0)
        {
            _repository.RemoveRange(removals);
        }

        if (additions.Length != 0)
        {
            await _repository.AddRangeAsync(additions, cancellationToken);
        }

        await _repository.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new SupplierCategoryReplacementResult { Outcome = SupplierCategoryReplacementOutcome.Succeeded };
    }

    private async Task<int?> ResolveAllowedSupplierIdAsync(
        ClaimsPrincipal principal, SupplierEligibilityOperation operation, CancellationToken cancellationToken)
    {
        var identity = await _identityService.ResolveAsync(principal, cancellationToken);
        var eligibility = _supplierEligibilityService.Evaluate(identity, operation);
        return identity.Status == SupplierIdentityStatus.Resolved && identity.SupplierId is > 0 && eligibility.IsAllowed
            ? identity.SupplierId
            : null;
    }
}
