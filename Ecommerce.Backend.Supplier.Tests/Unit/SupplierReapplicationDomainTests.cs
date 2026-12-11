using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Validators.Supplier;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Domain.Enums.Supplier;
using FluentValidation.TestHelper;
using Xunit;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class SupplierReapplicationDomainTests
{
    [Fact]
    public void RejectedSupplierCanReapplyAndCurrentReasonIsCleared()
    {
        var supplier = CreateSupplier();
        supplier.Reject("  Synthetic prior review reason.  ");

        supplier.Reapply();

        Assert.Equal(SupplierApprovalStatus.Pending, supplier.ApprovalStatus);
        Assert.Null(supplier.RejectionReason);
    }

    [Theory]
    [InlineData(SupplierApprovalStatus.Pending)]
    [InlineData(SupplierApprovalStatus.Approved)]
    public void NonRejectedSupplierCannotReapply(SupplierApprovalStatus status)
    {
        var supplier = CreateSupplier();
        if (status == SupplierApprovalStatus.Approved)
        {
            supplier.Approve();
        }

        Assert.Throws<InvalidOperationException>(supplier.Reapply);
    }

    [Fact]
    public void ReplacementResetInvalidatesAnActiveScanLeaseAndRestartsAttempts()
    {
        var now = DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Utc);
        var job = new SupplierIdentityDocumentScanJob
        {
            SupplierIdentityDocumentId = 17,
            NextAttemptAtUtc = now.AddMinutes(-1)
        };
        Assert.True(job.TryClaim(now, Guid.NewGuid(), TimeSpan.FromMinutes(2), maximumAttempts: 3));
        var staleLeaseId = job.LeaseId!.Value;

        job.ResetForReplacement(now);

        Assert.Equal(SupplierIdentityDocumentScanJobStatus.Queued, job.Status);
        Assert.Equal(0, job.AttemptCount);
        Assert.Equal(now, job.NextAttemptAtUtc);
        Assert.Null(job.LeaseId);
        Assert.Null(job.LeaseExpiresAtUtc);
        Assert.Null(job.LastFailureCode);
        Assert.False(job.TryComplete(staleLeaseId, now));
        Assert.False(job.TryRecordFailure(staleLeaseId, now,
            SupplierIdentityDocumentScanJobFailureCode.ScannerUnavailable, true, 3, now));
    }

    [Fact]
    public async Task ReapplicationValidatorAllowsOptionalReplacementDocumentsAndChecksRequiredFields()
    {
        var validator = new ReapplySupplierRequestValidator();
        var valid = ValidRequest();

        var validResult = await validator.TestValidateAsync(valid);
        Assert.True(validResult.IsValid);

        var invalidResult = await validator.TestValidateAsync(ValidRequest(
            businessRegistrationNumber: new string('x', 51),
            businessOfficialMail: "not-an-email",
            contactNumber: string.Empty));
        Assert.False(invalidResult.IsValid);
        invalidResult.ShouldHaveValidationErrorFor(request => request.BusinessRegistrationNumber);
        invalidResult.ShouldHaveValidationErrorFor(request => request.BusinessOfficialMail);
        invalidResult.ShouldHaveValidationErrorFor(request => request.ContactNumber);
    }

    private static SupplierEntity CreateSupplier() => new()
    {
        ApplicationUserId = Guid.NewGuid(),
        BusinessName = "Synthetic business",
        OwnerContactName = "Synthetic owner",
        Phone = "0110000000",
        District = "Colombo",
        BusinessRegistrationNumber = "REAPPLY-TEST",
        BusinessType = "Retail",
        BusinessOfficialMail = "business@example.test",
        BusinessAddress = "1 Synthetic Street",
        CityOrTown = "Colombo",
        OwnerResidentialAddress = "2 Synthetic Street",
        OwnerNicNumber = "199001234567",
        OwnerMobileNumber = "0770000000"
    };

    private static ReapplySupplierRequest ValidRequest(
        string businessRegistrationNumber = "REAPPLY-UPDATED",
        string businessOfficialMail = "business@example.test",
        string contactNumber = "0110000000") => new()
    {
        AccountEmail = "supplier@example.test",
        Password = "synthetic-password",
        BusinessName = "Synthetic updated business",
        BusinessRegistrationNumber = businessRegistrationNumber,
        ContactNumber = contactNumber,
        District = "Colombo",
        BusinessType = "Retail",
        BusinessOfficialMail = businessOfficialMail,
        BusinessAddress = "1 Synthetic Street",
        CityOrTown = "Colombo",
        FullName = "Synthetic owner",
        ResidentialAddress = "2 Synthetic Street",
        NICNumber = "199001234567",
        MobileNumber = "0770000000",
        CategoryIds = [1]
    };
}
