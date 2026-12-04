using System.Security.Claims;
using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;
using Ecommerce_Backend.Application.Services.Implementations.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Category;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Xunit;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class SupplierCategoryEligibilityTests
{
    [Fact]
    public async Task ApprovedSupplierRetainsCategoryReadAccess()
    {
        var identity = ResolvedIdentity(SupplierApprovalStatus.Approved);
        var supplierCategories = new FakeSupplierCategoryRepository(
        [
            new SupplierCategory { SupplierId = identity.SupplierId!.Value, CategoryId = 12 },
            new SupplierCategory { SupplierId = identity.SupplierId.Value, CategoryId = 18 }
        ]);
        using var dbContext = CreateDbContext();
        var service = CreateService(identity, supplierCategories, dbContext);

        var result = await service.GetSelectedCategoryIdsAsync(Principal(), default);

        Assert.Equal(new[] { 12, 18 }, result);
        Assert.Equal(1, supplierCategories.ReadCalls);
    }

    [Fact]
    public async Task PendingSupplierCannotReadProtectedCategoryOperations()
    {
        var identity = ResolvedIdentity(SupplierApprovalStatus.Pending);
        var supplierCategories = new FakeSupplierCategoryRepository([]);
        using var dbContext = CreateDbContext();
        var service = CreateService(identity, supplierCategories, dbContext);

        var result = await service.GetSelectedCategoryIdsAsync(Principal(), default);

        Assert.Null(result);
        Assert.Equal(0, supplierCategories.ReadCalls);
    }

    private static SupplierCategoryService CreateService(
        SupplierIdentityResult identity,
        FakeSupplierCategoryRepository supplierCategories,
        ApplicationDbContext dbContext)
    {
        return new SupplierCategoryService(
            new StubSupplierIdentityService(identity),
            new SupplierEligibilityService(),
            new StubCategoryEligibilityService(),
            supplierCategories,
            dbContext);
    }

    private static ApplicationDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer("Server=localhost;Database=NotAccessed;Integrated Security=true")
            .Options;
        return new ApplicationDbContext(options);
    }

    private static SupplierIdentityResult ResolvedIdentity(SupplierApprovalStatus status) => new()
    {
        Status = SupplierIdentityStatus.Resolved,
        ApplicationUserId = Guid.NewGuid(),
        SupplierId = 9,
        ApprovalStatus = status
    };

    private static ClaimsPrincipal Principal() => new(
        new ClaimsIdentity([new Claim("sub", Guid.NewGuid().ToString("D"))], "test"));

    private sealed class StubSupplierIdentityService(SupplierIdentityResult result) : ISupplierIdentityService
    {
        public Task<SupplierIdentityResult> ResolveAsync(ClaimsPrincipal principal, CancellationToken cancellationToken)
        {
            return Task.FromResult(result);
        }
    }

    private sealed class StubCategoryEligibilityService : ICategoryEligibilityService
    {
        public Task<bool> AreEligibleSubcategoriesAsync(
            IReadOnlyCollection<int> categoryIds, CancellationToken cancellationToken) => Task.FromResult(true);
    }

    private sealed class FakeSupplierCategoryRepository(IEnumerable<SupplierCategory> categories)
        : ISupplierCategoryRepository
    {
        private readonly List<SupplierCategory> _categories = categories.ToList();

        internal int ReadCalls { get; private set; }

        public Task<IReadOnlyList<SupplierCategory>> GetBySupplierIdAsync(
            int supplierId, CancellationToken cancellationToken)
        {
            ReadCalls++;
            IReadOnlyList<SupplierCategory> result = _categories
                .Where(category => category.SupplierId == supplierId).ToArray();
            return Task.FromResult(result);
        }

        public Task<IReadOnlyList<SupplierCategory>> GetTrackedBySupplierIdAsync(
            int supplierId, CancellationToken cancellationToken) => GetBySupplierIdAsync(supplierId, cancellationToken);

        public Task AddRangeAsync(IEnumerable<SupplierCategory> associations, CancellationToken cancellationToken)
        {
            _categories.AddRange(associations);
            return Task.CompletedTask;
        }

        public void RemoveRange(IEnumerable<SupplierCategory> associations)
        {
            foreach (var association in associations)
            {
                _categories.Remove(association);
            }
        }

        public Task<int> SaveChangesAsync(CancellationToken cancellationToken) => Task.FromResult(1);
    }
}
