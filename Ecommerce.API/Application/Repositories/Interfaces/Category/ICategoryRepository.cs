using CategoryEntity = Ecommerce_Backend.Domain.Entities.Category.Category;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Category;

public interface ICategoryRepository
{
    Task<CategoryEntity> AddAsync(CategoryEntity category, CancellationToken cancellationToken);
    Task<CategoryEntity?> GetByIdAsync(int categoryId, CancellationToken cancellationToken);
    Task<CategoryEntity?> GetTrackedByIdAsync(int categoryId, CancellationToken cancellationToken);
    Task<IReadOnlyList<CategoryEntity>> ListAsync(CancellationToken cancellationToken);
    Task<bool> ExistsByNameAsync(string name, int? excludeCategoryId, CancellationToken cancellationToken);
    Task<bool> HasChildrenAsync(int categoryId, CancellationToken cancellationToken);
    Task<int> SaveChangesAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<int>> GetEligibleSubcategoryIdsAsync(IReadOnlyCollection<int> categoryIds, CancellationToken cancellationToken);
}
