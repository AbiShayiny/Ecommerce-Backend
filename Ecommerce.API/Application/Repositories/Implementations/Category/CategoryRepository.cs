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
}
