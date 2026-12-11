using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Xunit;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class SupplierApprovalTransitionTests
{
    [Fact]
    public void Reject_StoresTrimmedReasonAndSetsRejectedStatus()
    {
        var supplier = CreateSupplier();

        supplier.Reject("  Incomplete documents.  ");

        Assert.Equal(SupplierApprovalStatus.Rejected, supplier.ApprovalStatus);
        Assert.Equal("Incomplete documents.", supplier.RejectionReason);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\r\n")]
    public void Reject_RequiresNonWhitespaceReason(string reason)
    {
        var supplier = CreateSupplier();

        Assert.Throws<ArgumentException>(() => supplier.Reject(reason));

        Assert.Equal(SupplierApprovalStatus.Pending, supplier.ApprovalStatus);
        Assert.Null(supplier.RejectionReason);
    }

    [Fact]
    public void Reject_RejectsReasonLongerThanMaximum()
    {
        var supplier = CreateSupplier();
        var reason = new string('x', SupplierEntity.MaximumRejectionReasonLength + 1);

        Assert.Throws<ArgumentException>(() => supplier.Reject(reason));

        Assert.Equal(SupplierApprovalStatus.Pending, supplier.ApprovalStatus);
        Assert.Null(supplier.RejectionReason);
    }

    [Fact]
    public void Reject_OnlyAllowsPendingSupplier()
    {
        var supplier = CreateSupplier();
        supplier.Approve();

        Assert.Throws<InvalidOperationException>(() => supplier.Reject("Incomplete documents."));
    }

    [Fact]
    public void ReapplyClearsRejectionReasonAndPendingSupplierCanBeApproved()
    {
        var supplier = CreateSupplier();
        supplier.Reject("Incomplete documents.");
        supplier.Reapply();

        supplier.Approve();

        Assert.Equal(SupplierApprovalStatus.Approved, supplier.ApprovalStatus);
        Assert.Null(supplier.RejectionReason);
    }
    [Fact]
    public void Approve_OnlyAllowsPendingSupplier()
    {
        var supplier = CreateSupplier();
        supplier.Approve();

        Assert.Throws<InvalidOperationException>(() => supplier.Approve());
    }

    [Fact]
    public void Configuration_MapsNullableBoundedReasonAndStatusConstraint()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer("Server=localhost;Database=NotAccessed;Integrated Security=true")
            .Options;
        using var dbContext = new ApplicationDbContext(options);

        var supplierType = dbContext.GetService<IDesignTimeModel>()
            .Model.FindEntityType(typeof(SupplierEntity))!;
        var reason = supplierType.FindProperty(nameof(SupplierEntity.RejectionReason))!;
        var constraint = Assert.Single(supplierType.GetCheckConstraints(), item => item.Name == "CK_Suppliers_RejectionReason_ApprovalStatus");

        Assert.True(reason.IsNullable);
        Assert.Equal(SupplierEntity.MaximumRejectionReasonLength, reason.GetMaxLength());
        Assert.Equal("CK_Suppliers_RejectionReason_ApprovalStatus", constraint.Name);
        Assert.Contains("[ApprovalStatus] = 3", constraint.Sql);
        Assert.Contains("[RejectionReason] IS NULL", constraint.Sql);
    }

    [Fact]
    public void Configuration_MapsSqlServerRowVersionConcurrencyToken()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer("Server=localhost;Database=NotAccessed;Integrated Security=true")
            .Options;
        using var dbContext = new ApplicationDbContext(options);

        var supplierType = dbContext.GetService<IDesignTimeModel>()
            .Model.FindEntityType(typeof(SupplierEntity))!;
        var rowVersion = supplierType.FindProperty(nameof(SupplierEntity.RowVersion))!;

        Assert.Equal(typeof(byte[]), rowVersion.ClrType);
        Assert.True(rowVersion.IsConcurrencyToken);
        Assert.Equal(ValueGenerated.OnAddOrUpdate, rowVersion.ValueGenerated);
        Assert.Equal("rowversion", rowVersion.GetColumnType());
    }

    [Fact]
    public void ReviewHistoryConfiguration_UsesBoundedReasonAndRestrictiveForeignKeys()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer("Server=localhost;Database=NotAccessed;Integrated Security=true")
            .Options;
        using var dbContext = new ApplicationDbContext(options);

        var model = dbContext.GetService<IDesignTimeModel>().Model;
        var historyType = model.FindEntityType(typeof(Ecommerce_Backend.Domain.Entities.Supplier.SupplierReviewHistory))!;
        var reason = historyType.FindProperty("RejectionReason")!;
        var transitionConstraint = Assert.Single(historyType.GetCheckConstraints());
        var supplierRelationship = Assert.Single(historyType.GetForeignKeys(), foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(SupplierEntity));
        var reviewerRelationship = Assert.Single(historyType.GetForeignKeys(), foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(Ecommerce_Backend.Domain.Entities.Identity.ApplicationUser));

        Assert.True(reason.IsNullable);
        Assert.Equal(SupplierEntity.MaximumRejectionReasonLength, reason.GetMaxLength());
        Assert.Equal("CK_SupplierReviewHistory_ValidTransition", transitionConstraint.Name);
        Assert.Contains("[PreviousApprovalStatus] = 1", transitionConstraint.Sql);
        Assert.Contains("[ResultingApprovalStatus] = 3", transitionConstraint.Sql);
        Assert.Equal(DeleteBehavior.Restrict, supplierRelationship.DeleteBehavior);
        Assert.Equal(DeleteBehavior.Restrict, reviewerRelationship.DeleteBehavior);
    }

    private static SupplierEntity CreateSupplier() => new()
    {
        ApplicationUserId = Guid.NewGuid(),
        BusinessName = "Business",
        OwnerContactName = "Owner",
        Phone = "0111234567",
        District = "Colombo",
        BusinessRegistrationNumber = "BR-001",
        BusinessType = "Retail",
        BusinessOfficialMail = "business@example.test",
        BusinessAddress = "1 Main Street",
        CityOrTown = "Colombo",
        OwnerResidentialAddress = "2 Main Street",
        OwnerNicNumber = "123456789V",
        OwnerMobileNumber = "0771234567"
    };
}
