using Ecommerce_Backend.Application.Repositories.Interfaces.Category;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using CategoryEntity = Ecommerce_Backend.Domain.Entities.Category.Category;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Category;

public sealed class CategoryRepository : ICategoryRepository
{
    private readonly ApplicationDbContext _dbContext;

    public CategoryRepository(ApplicationDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    public async Task<CategoryEntity> AddAsync(CategoryEntity category, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(category);
        cancellationToken.ThrowIfCancellationRequested();

        await _dbContext.Set<CategoryEntity>().AddAsync(category, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return category;
    }

    public Task<CategoryEntity?> GetByIdAsync(int categoryId, CancellationToken cancellationToken)
    {
        return _dbContext.Set<CategoryEntity>().AsNoTracking()
            .SingleOrDefaultAsync(category => category.Id == categoryId, cancellationToken);
    }

    public Task<CategoryEntity?> GetTrackedByIdAsync(int categoryId, CancellationToken cancellationToken)
    {
        return _dbContext.Set<CategoryEntity>().AsTracking()
            .SingleOrDefaultAsync(category => category.Id == categoryId, cancellationToken);
    }

    public async Task<IReadOnlyList<CategoryEntity>> ListAsync(CancellationToken cancellationToken)
    {
        return await _dbContext.Set<CategoryEntity>().AsNoTracking()
            .OrderBy(category => category.Name)
            .ThenBy(category => category.Id)
            .ToListAsync(cancellationToken);
    }

    public Task<bool> ExistsByNameAsync(string name, int? excludeCategoryId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(name);

        var query = _dbContext.Set<CategoryEntity>().AsNoTracking()
            .Where(category => category.Name == name);

        if (excludeCategoryId.HasValue)
        {
            query = query.Where(category => category.Id != excludeCategoryId.Value);
        }

        return query.AnyAsync(cancellationToken);
    }

    public Task<bool> HasChildrenAsync(int categoryId, CancellationToken cancellationToken)
    {
        return _dbContext.Set<CategoryEntity>().AsNoTracking()
            .AnyAsync(category => category.ParentCategoryId == categoryId, cancellationToken);
    }

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken)
    {
        return _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<int>> GetEligibleSubcategoryIdsAsync(
        IReadOnlyCollection<int> categoryIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(categoryIds);
        cancellationToken.ThrowIfCancellationRequested();

        var requestedIds = categoryIds.ToArray();
        if (requestedIds.Length == 0)
        {
            return Array.Empty<int>();
        }

        return await _dbContext.Set<CategoryEntity>().AsNoTracking()
            .Where(category => requestedIds.Contains(category.Id)
                && category.ParentCategoryId != null
                && category.IsActive
                && category.ParentCategory != null
                && category.ParentCategory.ParentCategoryId == null
                && category.ParentCategory.IsActive)
            .OrderBy(category => category.Id)
            .Select(category => category.Id)
            .ToListAsync(cancellationToken);
    }
}
