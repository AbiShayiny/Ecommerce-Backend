using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Application.Repositories.Implementations.Category;
using Ecommerce_Backend.Domain.Entities.Category;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed class SupplierMainCategoryEligibilityTests(SupplierIntegrationFixture fixture)
    : IClassFixture<SupplierIntegrationFixture>
{
    [Fact]
    public async Task MainCategoriesAndExistingSubcategoriesAreEligibleButInactiveAndOutsideAreNot()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var root = await db.Set<Category>().SingleAsync(category => category.Code == Category.ElectronicsCode);
        var mains = Enumerable.Range(0, 12).Select(i => new Category {
            Name = $"Main category {i}", Code = $"main-category-{i}", ParentId = root.Id, IsActive = true
        }).ToArray();
        var inactive = new Category { Name = "Inactive", Code = "inactive-test", ParentId = root.Id, IsActive = false };
        var outside = new Category { Name = "Other root", Code = "other-root", ParentId = null, IsActive = true };
        db.AddRange(mains); db.Add(inactive); db.Add(outside); await db.SaveChangesAsync();
        var outsideChild = new Category { Name = "Other child", Code = "other-child", ParentId = outside.Id, IsActive = true };
        db.Add(outsideChild); await db.SaveChangesAsync();
        var requested = mains.Select(category => category.Id).Concat([inactive.Id, outside.Id, outsideChild.Id, fixture.RegistrationCategoryId]).ToArray();
        var result = await new CategoryRepository(db).GetEligibleSubcategoryIdsAsync(requested, default);
        Assert.All(mains, category => Assert.Contains(category.Id, result));
        Assert.Contains(fixture.RegistrationCategoryId, result);
        Assert.DoesNotContain(inactive.Id, result);
        Assert.DoesNotContain(outside.Id, result);
        Assert.DoesNotContain(outsideChild.Id, result);
        Assert.DoesNotContain(root.Id, result);
    }
}
