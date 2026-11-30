using Ecommerce_Backend.Application.DTOs.Category;
using Ecommerce_Backend.Application.Repositories.Interfaces.Category;
using Ecommerce_Backend.Application.Services.Interfaces.Category;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using CategoryEntity = Ecommerce_Backend.Domain.Entities.Category.Category;

namespace Ecommerce_Backend.Application.Services.Implementations.Category;

public sealed class CategoryService(ICategoryRepository repository) : ICategoryService
{
    public async Task<IReadOnlyList<CategoryResponse>> ListPublicAsync(CancellationToken cancellationToken)
    {
        var categories = await repository.ReadAsync(false, cancellationToken);
        var byId = categories.ToDictionary(category => category.Id);
        return categories
            .Where(category => HasElectronicsPath(byId, category.Id, requireActive: true))
            .Select(category => Map(category, forAdmin: false))
            .ToArray();
    }

    public async Task<IReadOnlyList<CategoryResponse>> ListAdminAsync(CancellationToken cancellationToken)
    {
        var categories = await repository.ReadAsync(false, cancellationToken);
        return categories.Select(category => Map(category, forAdmin: true)).ToArray();
    }

    public async Task<bool> IsElectronicsEligibleAsync(int categoryId, CancellationToken cancellationToken)
    {
        var categories = await repository.ReadAsync(false, cancellationToken);
        return HasElectronicsPath(categories.ToDictionary(category => category.Id), categoryId, requireActive: true);
    }

    public Task<CategoryWriteResult> CreateAsync(CreateCategoryRequest request, CancellationToken cancellationToken) =>
        WriteAsync(categories =>
        {
            if (categories.Values.Any(category =>
                string.Equals(category.Code, request.Code, StringComparison.OrdinalIgnoreCase)))
            {
                return new(CategoryWriteStatus.Conflict, Error: "The category code already exists.");
            }

            if (!HasElectronicsPath(categories, request.ParentId, requireActive: false))
            {
                return InvalidParent();
            }

            var category = new CategoryEntity
            {
                Code = request.Code,
                Name = request.Name.Trim(),
                ParentId = request.ParentId
            };
            repository.Add(category);
            return new(CategoryWriteStatus.Success, category);
        }, cancellationToken);

    public Task<CategoryWriteResult> UpdateAsync(
        int id, UpdateCategoryRequest request, CancellationToken cancellationToken) =>
        WriteAsync(categories =>
        {
            if (!categories.TryGetValue(id, out var category))
            {
                return new(CategoryWriteStatus.NotFound, Error: "Category not found.");
            }

            if (!category.RowVersion.AsSpan().SequenceEqual(request.RowVersion))
            {
                return new(CategoryWriteStatus.Conflict, Error: "The category changed. Reload it and try again.");
            }

            if (category.Code == CategoryEntity.ElectronicsCode)
            {
                if (request.ParentId.HasValue || !request.IsActive)
                {
                    return new(CategoryWriteStatus.Invalid, Error: "The Electronics root must remain active and parentless.");
                }
            }
            else if (request.ParentId is not int parentId ||
                !HasElectronicsPath(categories, parentId, requireActive: false, excludedId: id))
            {
                return InvalidParent();
            }

            category.Name = request.Name.Trim();
            category.ParentId = request.ParentId;
            category.IsActive = request.IsActive;
            return new(CategoryWriteStatus.Success, category);
        }, cancellationToken);

    private async Task<CategoryWriteResult> WriteAsync(
        Func<IReadOnlyDictionary<int, CategoryEntity>, PendingWrite> prepare,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var transaction = await repository.BeginHierarchyWriteAsync(cancellationToken);
            var categories = (await repository.ReadAsync(true, cancellationToken)).ToDictionary(category => category.Id);
            if (!categories.Values.Any(category =>
                category.Code == CategoryEntity.ElectronicsCode && category.ParentId is null && category.IsActive))
            {
                return new(CategoryWriteStatus.RootUnavailable, Error: "The Electronics root is unavailable.");
            }

            var pending = prepare(categories);
            if (pending.Category is null)
            {
                return new(pending.Status, Error: pending.Error);
            }

            await repository.SaveAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new(CategoryWriteStatus.Success, Map(pending.Category, forAdmin: true));
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(CategoryWriteStatus.Conflict, Error: "The category changed. Reload it and try again.");
        }
        catch (DbUpdateException exception) when (exception.GetBaseException() is SqlException { Number: 2601 or 2627 })
        {
            return new(CategoryWriteStatus.Conflict, Error: "The category code already exists.");
        }
        catch (Exception exception) when (exception.GetBaseException() is SqlException { Number: 1205 })
        {
            return new(CategoryWriteStatus.Conflict, Error: "A concurrent category edit conflicted. Reload and try again.");
        }
    }

    private static bool HasElectronicsPath(
        IReadOnlyDictionary<int, CategoryEntity> categories, int categoryId, bool requireActive, int? excludedId = null)
    {
        var visited = new HashSet<int>();
        while (categoryId != excludedId && visited.Add(categoryId) &&
            categories.TryGetValue(categoryId, out var category))
        {
            if (requireActive && !category.IsActive)
            {
                return false;
            }

            if (category.ParentId is not int parentId)
            {
                return category.Code == CategoryEntity.ElectronicsCode;
            }

            categoryId = parentId;
        }

        return false;
    }

    private static CategoryResponse Map(CategoryEntity category, bool forAdmin) =>
        new(category.Id, category.Code, category.Name, category.ParentId, category.IsActive)
        {
            RowVersion = forAdmin ? category.RowVersion : null
        };

    private static PendingWrite InvalidParent() =>
        new(CategoryWriteStatus.Invalid, Error: "Select an Electronics parent outside the category's own subtree.");

    private sealed record PendingWrite(
        CategoryWriteStatus Status, CategoryEntity? Category = null, string? Error = null);
}
