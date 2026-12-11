using Ecommerce.Backend.Supplier.Tests.TestDoubles;
using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Services.Implementations.Supplier;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class SupplierManagementServiceTests
{
    private static readonly Guid ReviewerAdminId = Guid.NewGuid();

    [Fact]
    public async Task GetPendingAsyncReturnsOnlyPendingProfilesAndTheirAccountEmail()
    {
        var pending = FakeSupplierRepository.CreateSupplier(1, SupplierApprovalStatus.Pending, "pending@example.test");
        var repository = new FakeSupplierRepository(
        [
            pending,
            FakeSupplierRepository.CreateSupplier(2, SupplierApprovalStatus.Approved, "approved@example.test"),
            FakeSupplierRepository.CreateSupplier(3, SupplierApprovalStatus.Rejected, "rejected@example.test")
        ]);
        var service = new SupplierManagementService(repository);

        var result = await service.GetPendingAsync(default);

        var supplier = Assert.Single(result);
        Assert.Equal(pending.Id, supplier.Id);
        Assert.Equal("pending@example.test", supplier.Email);
        Assert.Equal(SupplierApprovalStatus.Pending, supplier.ApprovalStatus);
        Assert.Equal(pending.BusinessName, supplier.BusinessName);
        Assert.Equal(pending.OwnerContactName, supplier.OwnerContactName);
        Assert.Equal(pending.OwnerMobileNumber, supplier.OwnerMobileNumber);
        Assert.DoesNotContain(typeof(SupplierManagementResponse).GetProperties(),
            property => property.Name is "OwnerNicNumber" or "OwnerResidentialAddress");
        Assert.DoesNotContain(typeof(SupplierManagementResponse).GetProperties(),
            property => property.Name.Contains("Storage", StringComparison.OrdinalIgnoreCase)
                || property.Name.Contains("Document", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task AdminListReturnsFilteredPageAndCompletePaginationMetadata()
    {
        var repository = new FakeSupplierRepository(
        [
            FakeSupplierRepository.CreateSupplier(1, SupplierApprovalStatus.Pending, "one@example.test"),
            FakeSupplierRepository.CreateSupplier(2, SupplierApprovalStatus.Approved, "two@example.test"),
            FakeSupplierRepository.CreateSupplier(3, SupplierApprovalStatus.Approved, "three@example.test")
        ]);
        var service = new SupplierManagementService(repository);

        var result = await service.GetAdminListAsync(new AdminSupplierListQuery
        {
            Page = 1,
            PageSize = 1,
            ApprovalStatus = SupplierApprovalStatus.Approved
        }, default);

        Assert.Single(result.Items);
        Assert.Equal(2, result.TotalCount);
        Assert.Equal(2, result.TotalPages);
        Assert.False(result.HasPreviousPage);
        Assert.True(result.HasNextPage);
        Assert.Equal(SupplierApprovalStatus.Approved, result.Items[0].ApprovalStatus);
    }

    [Fact]
    public async Task AdminDetailsReturnsReviewHistoryWithoutSensitiveProfileFields()
    {
        var supplier = FakeSupplierRepository.CreateSupplier(7, SupplierApprovalStatus.Pending, "details@example.test");
        var repository = new FakeSupplierRepository([supplier]);
        var service = new SupplierManagementService(repository);
        await service.RejectAsync(supplier.Id, "Synthetic audit reason.", ReviewerAdminId, default);

        var details = await service.GetAdminDetailsAsync(supplier.Id, default);

        Assert.NotNull(details);
        Assert.Equal("details@example.test", details.AccountEmail);
        Assert.Equal(SupplierApprovalStatus.Rejected, details.ApprovalStatus);
        Assert.Equal("Synthetic audit reason.", details.RejectionReason);
        var history = Assert.Single(details.ReviewHistory);
        Assert.Equal(ReviewerAdminId, history.ReviewedByAdminId);
        Assert.Equal(DateTimeKind.Utc, history.ReviewedAtUtc.Kind);
        Assert.DoesNotContain(typeof(AdminSupplierDetailsResponse).GetProperties(),
            property => property.Name.Contains("Nic", StringComparison.OrdinalIgnoreCase)
                || property.Name.Contains("ResidentialAddress", StringComparison.OrdinalIgnoreCase)
                || property.Name.Contains("Storage", StringComparison.OrdinalIgnoreCase)
                || property.Name.Contains("ApplicationUserId", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task AdminDetailsReturnsNullForMissingSupplier()
    {
        var service = new SupplierManagementService(new FakeSupplierRepository([]));

        var details = await service.GetAdminDetailsAsync(800, default);

        Assert.Null(details);
    }

    [Fact]
    public async Task ApprovePendingSupplierPersistsApprovedStatus()
    {
        var pending = FakeSupplierRepository.CreateSupplier(1, SupplierApprovalStatus.Pending, "pending@example.test");
        var repository = new FakeSupplierRepository([pending]);
        var service = new SupplierManagementService(repository, new CleanDocumentReview());

        var result = await service.ApproveAsync(1, ReviewerAdminId, default);

        Assert.Equal(SupplierManagementOutcome.Succeeded, result.Outcome);
        Assert.Equal(SupplierApprovalStatus.Approved, pending.ApprovalStatus);
        Assert.Null(pending.RejectionReason);
        Assert.Equal(1, repository.SaveChangesCount);
        var history = Assert.Single(repository.ReviewHistory);
        Assert.Equal(pending.Id, history.SupplierId);
        Assert.Equal(SupplierApprovalStatus.Pending, history.PreviousApprovalStatus);
        Assert.Equal(SupplierApprovalStatus.Approved, history.ResultingApprovalStatus);
        Assert.Null(history.RejectionReason);
        Assert.Equal(ReviewerAdminId, history.ReviewedByAdminId);
        Assert.Equal(DateTimeKind.Utc, history.ReviewedAtUtc.Kind);
    }
    [Fact]
    public async Task DirectApprovalOfRejectedSupplierIsDeniedAndPreservesReason()
    {
        var rejected = FakeSupplierRepository.CreateSupplier(1, SupplierApprovalStatus.Rejected,
            "supplier@example.test", "Incomplete documents.");
        var repository = new FakeSupplierRepository([rejected]);
        var service = new SupplierManagementService(repository, new CleanDocumentReview());

        var result = await service.ApproveAsync(1, ReviewerAdminId, default);

        Assert.Equal(SupplierManagementOutcome.InvalidStatus, result.Outcome);
        Assert.Equal(SupplierApprovalStatus.Rejected, rejected.ApprovalStatus);
        Assert.Equal("Incomplete documents.", rejected.RejectionReason);
        Assert.Equal(0, repository.SaveReviewCalls);
        Assert.Empty(repository.ReviewHistory);
    }
    [Fact]
    public async Task RejectPendingSupplierPersistsStatusAndReason()
    {
        var pending = FakeSupplierRepository.CreateSupplier(1, SupplierApprovalStatus.Pending, "supplier@example.test");
        var repository = new FakeSupplierRepository([pending]);
        var service = new SupplierManagementService(repository);

        var result = await service.RejectAsync(1, "  Incomplete documents.  ", ReviewerAdminId, default);

        Assert.Equal(SupplierManagementOutcome.Succeeded, result.Outcome);
        Assert.Equal(SupplierApprovalStatus.Rejected, pending.ApprovalStatus);
        Assert.Equal("Incomplete documents.", pending.RejectionReason);
        Assert.Equal(1, repository.SaveChangesCount);
        var history = Assert.Single(repository.ReviewHistory);
        Assert.Equal(SupplierApprovalStatus.Pending, history.PreviousApprovalStatus);
        Assert.Equal(SupplierApprovalStatus.Rejected, history.ResultingApprovalStatus);
        Assert.Equal("Incomplete documents.", history.RejectionReason);
        Assert.Equal(ReviewerAdminId, history.ReviewedByAdminId);
        Assert.Equal(DateTimeKind.Utc, history.ReviewedAtUtc.Kind);
    }

    [Fact]
    public async Task RejectionReasonRemainsInHistoryAfterReapplicationAndLaterApproval()
    {
        var pending = FakeSupplierRepository.CreateSupplier(1, SupplierApprovalStatus.Pending, "supplier@example.test");
        var repository = new FakeSupplierRepository([pending]);
        var service = new SupplierManagementService(repository, new CleanDocumentReview());

        var rejected = await service.RejectAsync(1, "Incomplete documents.", ReviewerAdminId, default);
        pending.Reapply();
        var approved = await service.ApproveAsync(1, ReviewerAdminId, default);

        Assert.Equal(SupplierManagementOutcome.Succeeded, rejected.Outcome);
        Assert.Equal(SupplierManagementOutcome.Succeeded, approved.Outcome);
        Assert.Equal(SupplierApprovalStatus.Approved, pending.ApprovalStatus);
        Assert.Null(pending.RejectionReason);
        Assert.Collection(repository.ReviewHistory,
            rejection =>
            {
                Assert.Equal(SupplierApprovalStatus.Pending, rejection.PreviousApprovalStatus);
                Assert.Equal(SupplierApprovalStatus.Rejected, rejection.ResultingApprovalStatus);
                Assert.Equal("Incomplete documents.", rejection.RejectionReason);
            },
            approval =>
            {
                Assert.Equal(SupplierApprovalStatus.Pending, approval.PreviousApprovalStatus);
                Assert.Equal(SupplierApprovalStatus.Approved, approval.ResultingApprovalStatus);
                Assert.Null(approval.RejectionReason);
            });
    }
    [Fact]
    public async Task ApproveAlreadyApprovedSupplierReturnsInvalidStatus()
    {
        var approved = FakeSupplierRepository.CreateSupplier(1, SupplierApprovalStatus.Approved, "supplier@example.test");
        var repository = new FakeSupplierRepository([approved]);
        var service = new SupplierManagementService(repository);

        var result = await service.ApproveAsync(1, ReviewerAdminId, default);

        Assert.Equal(SupplierManagementOutcome.InvalidStatus, result.Outcome);
        Assert.Equal(0, repository.SaveChangesCount);
        Assert.Empty(repository.ReviewHistory);
    }

    [Theory]
    [InlineData(SupplierApprovalStatus.Approved)]
    [InlineData(SupplierApprovalStatus.Rejected)]
    public async Task RejectNonPendingSupplierReturnsInvalidStatus(SupplierApprovalStatus status)
    {
        var supplier = FakeSupplierRepository.CreateSupplier(1, status, "supplier@example.test");
        var repository = new FakeSupplierRepository([supplier]);
        var service = new SupplierManagementService(repository);

        var result = await service.RejectAsync(1, "A valid reason.", ReviewerAdminId, default);

        Assert.Equal(SupplierManagementOutcome.InvalidStatus, result.Outcome);
        Assert.Equal(0, repository.SaveChangesCount);
        Assert.Empty(repository.ReviewHistory);
    }

    [Fact]
    public async Task ConcurrentReviewReturnsConflictWithoutRetryingOrPersistingHistory()
    {
        var pending = FakeSupplierRepository.CreateSupplier(1, SupplierApprovalStatus.Pending, "supplier@example.test");
        var repository = new FakeSupplierRepository([pending]) { ThrowConcurrencyOnReviewSave = true };
        var service = new SupplierManagementService(repository, new CleanDocumentReview());

        var result = await service.ApproveAsync(1, ReviewerAdminId, default);

        Assert.Equal(SupplierManagementOutcome.ConcurrencyConflict, result.Outcome);
        Assert.Equal(1, repository.SaveReviewCalls);
        Assert.Empty(repository.ReviewHistory);
    }

    private sealed class CleanDocumentReview : Ecommerce_Backend.Application.Services.Interfaces.Supplier.ISupplierIdentityDocumentReviewService
    {
        public Task<SupplierIdentityDocumentReviewResult> RetrieveAsync(
            int supplierId, SupplierIdentityDocumentType documentType, Guid authenticatedAdminId,
            CancellationToken cancellationToken) =>
            Task.FromResult(new SupplierIdentityDocumentReviewResult(
                SupplierIdentityDocumentReviewOutcome.Success, [1, 2, 3], "image/jpeg", "synthetic.jpg"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(42)]
    public async Task ApproveUnknownOrInvalidSupplierIdReturnsNotFound(int id)
    {
        var repository = new FakeSupplierRepository([]);
        var service = new SupplierManagementService(repository, new CleanDocumentReview());

        var result = await service.ApproveAsync(id, ReviewerAdminId, default);

        Assert.Equal(SupplierManagementOutcome.NotFound, result.Outcome);
        Assert.Equal(0, repository.SaveChangesCount);
        Assert.Empty(repository.ReviewHistory);
    }
}
