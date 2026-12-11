using Ecommerce_Backend.Application.DTOs.Category;

namespace Ecommerce_Backend.Application.Services.Interfaces.Category;

public enum CategoryWriteStatus
{
    Success,
    Invalid,
    NotFound,
    Conflict,
    RootUnavailable
}

public sealed record CategoryWriteResult(
    CategoryWriteStatus Status, CategoryResponse? Category = null, string? Error = null);

public interface ICategoryService
{
    Task<IReadOnlyList<CategoryResponse>> ListPublicAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<CategoryResponse>> ListAdminAsync(CancellationToken cancellationToken);
    Task<bool> IsElectronicsEligibleAsync(int categoryId, CancellationToken cancellationToken);
    Task<CategoryWriteResult> CreateAsync(CreateCategoryRequest request, CancellationToken cancellationToken);
    Task<CategoryWriteResult> UpdateAsync(int id, UpdateCategoryRequest request, CancellationToken cancellationToken);
    Task<CategoryWriteResult> DeactivateAsync(int id, CancellationToken cancellationToken);
    Task<CategoryWriteResult> ReactivateAsync(int id, CancellationToken cancellationToken);
}
