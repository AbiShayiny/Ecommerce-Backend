using System.Data;
using Ecommerce_Backend.Application.Repositories.Interfaces.Category;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using CategoryEntity = Ecommerce_Backend.Domain.Entities.Category.Category;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Category;

public sealed class CategoryRepository(ApplicationDbContext dbContext) : ICategoryRepository
{
    public Task<List<CategoryEntity>> ReadAsync(bool trackChanges, CancellationToken cancellationToken)
    {
        var categories = dbContext.Set<CategoryEntity>();
        return (trackChanges ? categories.AsTracking() : categories.AsNoTracking())
            .OrderBy(category => category.Name).ThenBy(category => category.Id)
            .ToListAsync(cancellationToken);
    }

    public Task<IDbContextTransaction> BeginHierarchyWriteAsync(CancellationToken cancellationToken) =>
        dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

    public void Add(CategoryEntity category) => dbContext.Set<CategoryEntity>().Add(category);

    public Task SaveAsync(CancellationToken cancellationToken) => dbContext.SaveChangesAsync(cancellationToken);

    public Task<bool> HasChildrenAsync(int categoryId, CancellationToken cancellationToken) =>
        dbContext.Set<CategoryEntity>().AsNoTracking()
            .AnyAsync(category => category.ParentId == categoryId, cancellationToken);

    public async Task<IReadOnlyList<int>> GetEligibleSubcategoryIdsAsync(
        IReadOnlyCollection<int> categoryIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(categoryIds);
        cancellationToken.ThrowIfCancellationRequested();
        var requestedIds = categoryIds.Distinct().ToArray();
        if (requestedIds.Length == 0)
        {
            return Array.Empty<int>();
        }

        return await dbContext.Set<CategoryEntity>().AsNoTracking()
            .Where(category => requestedIds.Contains(category.Id)
                && category.ParentId != null
                && category.IsActive
                && category.ParentCategory != null
                && category.ParentCategory.IsActive
                && ((category.ParentCategory.ParentId == null
                     && category.ParentCategory.Code == CategoryEntity.ElectronicsCode)
                    || (category.ParentCategory.ParentId != null
                        && category.ParentCategory.ParentCategory != null
                        && category.ParentCategory.ParentCategory.ParentId == null
                        && category.ParentCategory.ParentCategory.Code == CategoryEntity.ElectronicsCode
                        && category.ParentCategory.ParentCategory.IsActive)))
            .OrderBy(category => category.Id)
            .Select(category => category.Id)
            .ToListAsync(cancellationToken);
    }
}
