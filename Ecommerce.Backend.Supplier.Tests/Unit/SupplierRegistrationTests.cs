using Ecommerce.Backend.Supplier.Tests.TestDoubles;
using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Services.Implementations.Supplier;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class SupplierRegistrationTests
{
    [Fact]
    public async Task NullRequestDoesNotStartWork()
    {
        var f = new RegistrationFixture();
        await Assert.ThrowsAsync<ArgumentNullException>(() => f.Service.RegisterAsync(null!, default));
        Assert.Empty(f.Events);
    }

    [Fact]
    public async Task AlreadyCancelledRequestDoesNotStartWork()
    {
        var f = new RegistrationFixture(); using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => f.Service.RegisterAsync(RegistrationFixture.Request(), cancellation.Token));
        Assert.Empty(f.Events);
    }

    [Fact]
    public async Task FinalizationConflictIsReturnedAndLockRemainsHeldUntilWorkFinishes()
    {
        var f = new RegistrationFixture(); f.Persistence.FinalOutcome = SupplierRegistrationOutcome.Conflict;
        f.Persistence.BeforeFinalize = token => Assert.True(f.Lock.IsCurrentOwner(token));
        Assert.Equal(SupplierRegistrationOutcome.Conflict,
            (await f.Service.RegisterAsync(RegistrationFixture.Request(), default)).Outcome);
        Assert.Equal(1, f.Persistence.Finalizations);
        Assert.Equal(1, Assert.Single(f.Lock.Streams).Disposals);
    }

    [Fact]
    public async Task BothDocumentsCompleteAndVerifyBeforeAccountFinalization()
    {
        var f = new RegistrationFixture();
        using var cancellation = new CancellationTokenSource();
        var request = RegistrationFixture.Request();
        var result = await f.Service.RegisterAsync(request, cancellation.Token);
        Assert.Equal(SupplierRegistrationOutcome.Succeeded, result.Outcome);
        Assert.Equal(new[] { "categories", "reserve", "upload-NicFront", "upload-NicBack",
            "verify-NicFront", "verify-NicBack", "finalize", "lease" }, f.Events);
        Assert.Equal(new[] { 2, 3 }, f.Persistence.Categories);
        Assert.Equal(cancellation.Token, f.Persistence.Token);
        Assert.Equal(cancellation.Token, f.Documents.Token);
        Assert.Equal(1, f.Persistence.Finalizations);
        Assert.Equal(1, Assert.Single(f.Lock.Streams).Disposals);
        Assert.Null(f.Persistence.Operation!.SupplierId);
        Assert.All(f.Persistence.Reservations!, d => Assert.Equal(f.Persistence.Operation.Id, d.OperationId));
        Assert.Equal(2, f.Persistence.Reservations!.Select(d => d.StorageKey).Distinct().Count());
        Assert.Equal(" Business ", request.BusinessName);
    }

    [Theory]
    [InlineData("", "valid lengthy password")]
    [InlineData("Business", "short")]
    public async Task InvalidRequestDoesNotReserveOrUpload(string business, string password)
    {
        var f = new RegistrationFixture();
        var result = await f.Service.RegisterAsync(RegistrationFixture.Request(business, password), default);
        Assert.Equal(SupplierRegistrationOutcome.InvalidRequest, result.Outcome);
        Assert.NotEmpty(result.Errors);
        Assert.Empty(f.Events);
    }

    [Fact]
    public async Task InvalidCategoriesPreventDocumentWork()
    {
        var f = new RegistrationFixture(); f.Persistence.Eligible = false;
        Assert.Equal(SupplierRegistrationOutcome.InvalidCategories,
            (await f.Service.RegisterAsync(RegistrationFixture.Request(), default)).Outcome);
        Assert.Null(f.Persistence.Operation);
        Assert.Equal(0, f.Documents.Uploads);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task InvalidFrontOrBackNeverCreatesAccount(int failingIndex)
    {
        var f = new RegistrationFixture();
        if (failingIndex == 1) f.Documents.UploadResults.Enqueue(SupplierRegistrationDocumentUploadOutcome.Completed);
        f.Documents.UploadResults.Enqueue(SupplierRegistrationDocumentUploadOutcome.InvalidContent);
        Assert.Equal(SupplierRegistrationOutcome.InvalidDocuments,
            (await f.Service.RegisterAsync(RegistrationFixture.Request(), default)).Outcome);
        Assert.Equal(failingIndex + 1, f.Documents.Uploads);
        Assert.Equal(0, f.Persistence.Finalizations);
        Assert.Empty(f.Lock.Streams);
    }

    [Theory]
    [InlineData(SupplierRegistrationDocumentUploadOutcome.Busy, SupplierRegistrationOutcome.Busy)]
    [InlineData(SupplierRegistrationDocumentUploadOutcome.ContentConflict, SupplierRegistrationOutcome.ReconciliationRequired)]
    [InlineData(SupplierRegistrationDocumentUploadOutcome.ReconciliationRequired, SupplierRegistrationOutcome.ReconciliationRequired)]
    public async Task UploadFailureIsNotTreatedAsCompletion(SupplierRegistrationDocumentUploadOutcome upload, SupplierRegistrationOutcome expected)
    {
        var f = new RegistrationFixture(); f.Documents.UploadResults.Enqueue(upload);
        Assert.Equal(expected, (await f.Service.RegisterAsync(RegistrationFixture.Request(), default)).Outcome);
        Assert.Equal(0, f.Persistence.Finalizations);
    }

    [Fact]
    public async Task ReservationFailureStopsBeforeUpload()
    {
        var f = new RegistrationFixture(); var failure = new IOException(); f.Persistence.ReserveFailure = failure;
        Assert.Same(failure, await Assert.ThrowsAsync<IOException>(() => f.Service.RegisterAsync(RegistrationFixture.Request(), default)));
        Assert.Equal(0, f.Documents.Uploads);
    }

    [Fact]
    public async Task LockContentionStopsBeforeFinalization()
    {
        var f = new RegistrationFixture(); f.Lock.Busy = true;
        Assert.Equal(SupplierRegistrationOutcome.Busy, (await f.Service.RegisterAsync(RegistrationFixture.Request(), default)).Outcome);
        Assert.Equal(2, f.Documents.Uploads);
        Assert.Equal(0, f.Persistence.Finalizations);
    }

    [Fact]
    public async Task FailedReverificationStopsAndReleasesLease()
    {
        var f = new RegistrationFixture(); f.Documents.Verification = SupplierRegistrationDocumentCompletionOutcome.IntegrityFailure;
        Assert.Equal(SupplierRegistrationOutcome.ReconciliationRequired,
            (await f.Service.RegisterAsync(RegistrationFixture.Request(), default)).Outcome);
        Assert.Equal(0, f.Persistence.Finalizations);
        Assert.Equal(1, Assert.Single(f.Lock.Streams).Disposals);
    }

    [Fact]
    public async Task FinalizationFailureAndLeaseFailurePreservePrimaryWithoutRetry()
    {
        var f = new RegistrationFixture();
        var primary = new DbUpdateConcurrencyException(); var cleanup = new IOException();
        f.Persistence.FinalFailure = primary; f.Lock.DisposalFailure = cleanup;
        Assert.Same(primary, await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => f.Service.RegisterAsync(RegistrationFixture.Request(), default)));
        Assert.Same(cleanup, Assert.Single(Assert.IsType<List<Exception>>(primary.Data["SupplierDocument.CleanupFailures"])));
        Assert.Equal(1, f.Persistence.Finalizations);
    }

    [Fact]
    public async Task CancellationIsPreservedAndDoesNotFinalize()
    {
        var f = new RegistrationFixture(); using var cancellation = new CancellationTokenSource();
        var primary = new OperationCanceledException(cancellation.Token); f.Documents.UploadFailure = primary;
        var actual = await Assert.ThrowsAsync<OperationCanceledException>(() => f.Service.RegisterAsync(RegistrationFixture.Request(), cancellation.Token));
        Assert.Same(primary, actual); Assert.Equal(cancellation.Token, actual.CancellationToken);
        Assert.Equal(0, f.Persistence.Finalizations);
    }

    [Fact]
    public void ProfileMappingPreservesValuesAndPendingApproval()
    {
        var request = RegistrationFixture.Request(); var userId = Guid.NewGuid();
        var profile = SupplierRegistrationPersistence.MapProfile(request, userId);
        Assert.Equal(userId, profile.ApplicationUserId);
        Assert.Equal(request.BusinessName, profile.BusinessName);
        Assert.Equal(request.FullName, profile.OwnerContactName);
        Assert.Equal(request.ContactNumber, profile.Phone);
        Assert.Equal(request.NICNumber, profile.OwnerNicNumber);
        Assert.Equal(request.ResidentialAddress, profile.OwnerResidentialAddress);
        Assert.Equal(request.BusinessRegistrationNumber, profile.BusinessRegistrationNumber);
        Assert.Equal(request.District, profile.District);
        Assert.Equal(request.BusinessDescription, profile.CompanyDescription);
        Assert.Equal(request.BusinessType, profile.BusinessType);
        Assert.Equal(request.BusinessOfficialMail, profile.BusinessOfficialMail);
        Assert.Equal(request.BusinessAddress, profile.BusinessAddress);
        Assert.Equal(request.CityOrTown, profile.CityOrTown);
        Assert.Equal(request.MobileNumber, profile.OwnerMobileNumber);
        Assert.Equal(SupplierApprovalStatus.Pending, profile.ApprovalStatus);
        Assert.Equal(0, profile.Id);
    }
}
