using Ecommerce_Backend.Application.Exceptions.Category;
using Ecommerce_Backend.Application.Repositories.Interfaces.Category;
using Ecommerce_Backend.Application.Services.Interfaces.Category;
using CategoryEntity = Ecommerce_Backend.Domain.Entities.Category.Category;

namespace Ecommerce_Backend.Application.Services.Implementations.Category;

public sealed class CategoryService : ICategoryService
{
    private readonly ICategoryRepository _repository;

    public CategoryService(ICategoryRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        _repository = repository;
    }

    public async Task<CategoryEntity> CreateParentAsync(
        string name, string? description, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateName(name);
        await EnsureUniqueNameAsync(name, null, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        return await _repository.AddAsync(new CategoryEntity
        {
            Name = name,
            Description = description,
            ParentCategoryId = null,
            IsActive = true
        }, cancellationToken);
    }

    public async Task<CategoryEntity?> CreateSubcategoryAsync(
        int parentCategoryId, string name, string? description, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateName(name);
        var parent = await _repository.GetByIdAsync(parentCategoryId, cancellationToken);
        if (parent is null)
        {
            return null;
        }

        if (parent.ParentCategoryId is not null)
        {
            throw new InvalidCategoryParentException();
        }

        await EnsureUniqueNameAsync(name, null, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return await _repository.AddAsync(new CategoryEntity
        {
            Name = name,
            Description = description,
            ParentCategoryId = parent.Id,
            IsActive = true
        }, cancellationToken);
    }

    public Task<CategoryEntity?> GetByIdAsync(int categoryId, CancellationToken cancellationToken)
    {
        return _repository.GetByIdAsync(categoryId, cancellationToken);
    }

    public Task<IReadOnlyList<CategoryEntity>> ListAsync(CancellationToken cancellationToken)
    {
        return _repository.ListAsync(cancellationToken);
    }

    public async Task<CategoryEntity?> UpdateAsync(
        int categoryId, string name, string? description, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateName(name);
        var category = await _repository.GetTrackedByIdAsync(categoryId, cancellationToken);
        if (category is null)
        {
            return null;
        }

        await EnsureUniqueNameAsync(name, categoryId, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        category.Name = name;
        category.Description = description;
        await _repository.SaveChangesAsync(cancellationToken);
        return category;
    }

    public Task<CategoryEntity?> DeactivateAsync(int categoryId, CancellationToken cancellationToken)
    {
        return SetActiveAsync(categoryId, false, cancellationToken);
    }

    public Task<CategoryEntity?> ReactivateAsync(int categoryId, CancellationToken cancellationToken)
    {
        return SetActiveAsync(categoryId, true, cancellationToken);
    }

    private async Task<CategoryEntity?> SetActiveAsync(
        int categoryId, bool isActive, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var category = await _repository.GetTrackedByIdAsync(categoryId, cancellationToken);
        if (category is null)
        {
            return null;
        }

        cancellationToken.ThrowIfCancellationRequested();
        category.IsActive = isActive;
        await _repository.SaveChangesAsync(cancellationToken);
        return category;
    }

    private async Task EnsureUniqueNameAsync(
        string name, int? excludeCategoryId, CancellationToken cancellationToken)
    {
        if (await _repository.ExistsByNameAsync(name, excludeCategoryId, cancellationToken))
        {
            throw new DuplicateCategoryNameException();
        }
    }

    private static void ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 200)
        {
            throw new ArgumentException("Category Name is required and must not exceed 200 characters.", nameof(name));
        }
    }
}
