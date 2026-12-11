using Microsoft.EntityFrameworkCore.Storage;
using CategoryEntity = Ecommerce_Backend.Domain.Entities.Category.Category;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Category;

public interface ICategoryRepository
{
    Task<List<CategoryEntity>> ReadAsync(bool trackChanges, CancellationToken cancellationToken);
    Task<IDbContextTransaction> BeginHierarchyWriteAsync(CancellationToken cancellationToken);
    void Add(CategoryEntity category);
    Task SaveAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<int>> GetEligibleSubcategoryIdsAsync(
        IReadOnlyCollection<int> categoryIds, CancellationToken cancellationToken);
    Task<bool> HasChildrenAsync(int categoryId, CancellationToken cancellationToken);
}
