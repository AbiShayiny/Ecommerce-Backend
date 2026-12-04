using CategoryEntity = Ecommerce_Backend.Domain.Entities.Category.Category;

namespace Ecommerce_Backend.Application.Services.Interfaces.Category;

/// <remarks>
/// Missing lookups return null. Invalid names throw ArgumentException; duplicate names
/// and attempts to create a third hierarchy level throw InvalidOperationException.
/// Database failures and cancellation propagate to the caller.
/// </remarks>
public interface ICategoryService
{
    Task<CategoryEntity> CreateParentAsync(string name, string? description, CancellationToken cancellationToken);
    Task<CategoryEntity?> CreateSubcategoryAsync(int parentCategoryId, string name, string? description, CancellationToken cancellationToken);
    Task<CategoryEntity?> GetByIdAsync(int categoryId, CancellationToken cancellationToken);
    Task<IReadOnlyList<CategoryEntity>> ListAsync(CancellationToken cancellationToken);
    Task<CategoryEntity?> UpdateAsync(int categoryId, string name, string? description, CancellationToken cancellationToken);
    Task<CategoryEntity?> DeactivateAsync(int categoryId, CancellationToken cancellationToken);
    Task<CategoryEntity?> ReactivateAsync(int categoryId, CancellationToken cancellationToken);
}
