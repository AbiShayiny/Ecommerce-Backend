using System.Text;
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

    public Task<CategoryWriteResult> CreateAsync(
        CreateCategoryRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return WriteAsync(categories =>
        {
            var root = FindElectronicsRoot(categories);
            if (root is null)
            {
                return new(CategoryWriteStatus.RootUnavailable, Error: "The Electronics root is unavailable.");
            }

            var code = string.IsNullOrWhiteSpace(request.Code) ? CreateCode(request.Name) : request.Code.Trim();
            if (categories.Values.Any(category =>
                    string.Equals(category.Code, code, StringComparison.OrdinalIgnoreCase)))
            {
                return new(CategoryWriteStatus.Conflict, Error: "The category code already exists.");
            }

            if (categories.Values.Any(category =>
                    string.Equals(category.Name, request.Name.Trim(), StringComparison.OrdinalIgnoreCase)))
            {
                return new(CategoryWriteStatus.Conflict, Error: "A category with this name already exists.");
            }

            var parentId = request.ParentId ?? root.Id;
            if (!HasValidParent(categories, parentId, excludedId: null, requireActive: false))
            {
                return InvalidParent();
            }

            var category = new CategoryEntity
            {
                Code = code,
                Name = request.Name.Trim(),
                Description = NormalizeDescription(request.Description),
                ParentId = parentId
            };
            repository.Add(category);
            return new(CategoryWriteStatus.Success, category);
        }, cancellationToken);
    }

    public Task<CategoryWriteResult> UpdateAsync(
        int id, UpdateCategoryRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return WriteAsync(categories =>
        {
            if (!categories.TryGetValue(id, out var category))
            {
                return new(CategoryWriteStatus.NotFound, Error: "Category not found.");
            }

            if (request.RowVersion is not { Length: 8 } ||
                !category.RowVersion.AsSpan().SequenceEqual(request.RowVersion))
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
                !HasValidParent(categories, parentId, id, requireActive: request.IsActive))
            {
                return InvalidParent();
            }

            if (categories.Values.Any(candidate => candidate.Id != id &&
                    string.Equals(candidate.Name, request.Name.Trim(), StringComparison.OrdinalIgnoreCase)))
            {
                return new(CategoryWriteStatus.Conflict, Error: "A category with this name already exists.");
            }

            category.Name = request.Name.Trim();
            category.Description = NormalizeDescription(request.Description);
            category.ParentId = request.ParentId;
            category.IsActive = request.IsActive;
            return new(CategoryWriteStatus.Success, category);
        }, cancellationToken);
    }

    public Task<CategoryWriteResult> DeactivateAsync(int id, CancellationToken cancellationToken) =>
        SetActiveAsync(id, isActive: false, cancellationToken);

    public Task<CategoryWriteResult> ReactivateAsync(int id, CancellationToken cancellationToken) =>
        SetActiveAsync(id, isActive: true, cancellationToken);

    private Task<CategoryWriteResult> SetActiveAsync(
        int id, bool isActive, CancellationToken cancellationToken) =>
        WriteAsync(categories =>
        {
            if (!categories.TryGetValue(id, out var category))
            {
                return new(CategoryWriteStatus.NotFound, Error: "Category not found.");
            }

            if (category.Code == CategoryEntity.ElectronicsCode)
            {
                return isActive
                    ? new(CategoryWriteStatus.Success, category)
                    : new(CategoryWriteStatus.Invalid, Error: "The Electronics root must remain active.");
            }

            if (isActive && (category.ParentId is not int parentId ||
                !HasValidParent(categories, parentId, id, requireActive: true)))
            {
                return InvalidParent();
            }

            category.IsActive = isActive;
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
            if (FindElectronicsRoot(categories) is not { IsActive: true })
            {
                return new(CategoryWriteStatus.RootUnavailable, Error: "The Electronics root is unavailable.");
            }

            var pending = prepare(categories);
            if (pending.Category is null || pending.Status != CategoryWriteStatus.Success)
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
        catch (DbUpdateException exception) when
            (exception.GetBaseException() is SqlException { Number: 2601 or 2627 })
        {
            return new(CategoryWriteStatus.Conflict, Error: "The category name or code already exists.");
        }
        catch (Exception exception) when (exception.GetBaseException() is SqlException { Number: 1205 })
        {
            return new(CategoryWriteStatus.Conflict, Error: "A concurrent category edit conflicted. Reload and try again.");
        }
    }

    private static bool HasValidParent(
        IReadOnlyDictionary<int, CategoryEntity> categories,
        int parentId,
        int? excludedId,
        bool requireActive)
    {
        if (!HasElectronicsPath(categories, parentId, requireActive, excludedId) ||
            !categories.TryGetValue(parentId, out var parent))
        {
            return false;
        }

        // The Supplier taxonomy supports Electronics -> parent -> selectable child only.
        return parent.Code == CategoryEntity.ElectronicsCode ||
            parent.ParentId is int rootId && categories.TryGetValue(rootId, out var root) &&
            root.Code == CategoryEntity.ElectronicsCode && root.ParentId is null;
    }

    private static CategoryEntity? FindElectronicsRoot(IReadOnlyDictionary<int, CategoryEntity> categories) =>
        categories.Values.SingleOrDefault(category =>
            category.Code == CategoryEntity.ElectronicsCode && category.ParentId is null);

    private static bool HasElectronicsPath(
        IReadOnlyDictionary<int, CategoryEntity> categories,
        int categoryId,
        bool requireActive,
        int? excludedId = null)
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

    private static string CreateCode(string name)
    {
        var output = new StringBuilder(64);
        var separator = false;
        foreach (var character in name.Trim().ToLowerInvariant())
        {
            if (character is >= 'a' and <= 'z' or >= '0' and <= '9')
            {
                if (separator && output.Length > 0 && output.Length < 64)
                {
                    output.Append('-');
                }

                separator = false;
                if (output.Length < 64)
                {
                    output.Append(character);
                }
            }
            else
            {
                separator = true;
            }
        }

        var code = output.ToString().Trim('-');
        return code.Length > 0 ? code : $"category-{Guid.NewGuid():N}";
    }

    private static string? NormalizeDescription(string? description) =>
        string.IsNullOrWhiteSpace(description) ? null : description.Trim();

    private static CategoryResponse Map(CategoryEntity category, bool forAdmin) =>
        new(category.Id, category.Code, category.Name, category.ParentId, category.IsActive)
        {
            Description = category.Description,
            RowVersion = forAdmin ? category.RowVersion : null
        };

    private static PendingWrite InvalidParent() =>
        new(CategoryWriteStatus.Invalid, Error: "Select a Category within the Electronics hierarchy.");

    private sealed record PendingWrite(
        CategoryWriteStatus Status, CategoryEntity? Category = null, string? Error = null);
}
