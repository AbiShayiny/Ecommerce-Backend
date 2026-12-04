using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Services.Implementations.Supplier;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class SupplierEligibilityServiceTests
{
    [Theory]
    [InlineData(SupplierEligibilityOperation.AccessOwnProfile)]
    [InlineData(SupplierEligibilityOperation.UpdateOwnProfile)]
    public void PendingSupplierCannotAccessProtectedProfileOrCategoryOperations(
        SupplierEligibilityOperation operation)
    {
        var result = new SupplierEligibilityService().Evaluate(
            Identity(SupplierApprovalStatus.Pending), operation);

        Assert.False(result.IsAllowed);
    }

    [Theory]
    [InlineData(SupplierEligibilityOperation.AccessOwnProfile)]
    [InlineData(SupplierEligibilityOperation.UpdateOwnProfile)]
    public void ApprovedSupplierRetainsProtectedProfileAndCategoryOperations(
        SupplierEligibilityOperation operation)
    {
        var result = new SupplierEligibilityService().Evaluate(
            Identity(SupplierApprovalStatus.Approved), operation);

        Assert.True(result.IsAllowed);
    }

    private static SupplierIdentityResult Identity(SupplierApprovalStatus status) => new()
    {
        Status = SupplierIdentityStatus.Resolved,
        ApplicationUserId = Guid.NewGuid(),
        SupplierId = 1,
        ApprovalStatus = status
    };
}
