using Ecommerce_Backend.Application.Repositories.Implementations.Supplier;
using Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Ecommerce_Backend.Infrastructure.ExternalServices.MalwareScanning;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class SupplierIdentityDocumentScanJobRepositoryTests
{
    private static readonly DateTime NowUtc = new(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void DueJobQuery_FiltersAndOrdersInDatabaseWithBoundedBatch()
    {
        using var dbContext = CreateModelOnlyContext();

        var sql = SupplierIdentityDocumentScanJobRepository.BuildDueJobIdsQuery(
                dbContext.Set<SupplierIdentityDocumentScanJob>(),
                NowUtc,
                maximumAttempts: 3,
                batchSize: 25)
            .ToQueryString();

        Assert.Contains("[Status] IN (1, 3)", sql);
        Assert.Contains("[NextAttemptAtUtc] <=", sql);
        Assert.Contains("[AttemptCount] <", sql);
        Assert.Contains("ORDER BY", sql);
        Assert.Contains("TOP", sql);
        Assert.Contains("[Id]", sql);
    }

    [Fact]
    public void TryClaim_ClaimsDueJobAndRejectsDuplicateClaim()
    {
        var job = NewJob(NowUtc);
        var firstLeaseId = Guid.NewGuid();

        Assert.True(job.TryClaim(NowUtc, firstLeaseId, TimeSpan.FromMinutes(5), maximumAttempts: 3));

        Assert.Equal(SupplierIdentityDocumentScanJobStatus.Leased, job.Status);
        Assert.Equal(1, job.AttemptCount);
        Assert.Equal(firstLeaseId, job.LeaseId);
        Assert.Equal(NowUtc.AddMinutes(5), job.LeaseExpiresAtUtc);
        Assert.False(job.TryClaim(NowUtc, Guid.NewGuid(), TimeSpan.FromMinutes(5), maximumAttempts: 3));
        Assert.Equal(firstLeaseId, job.LeaseId);
    }

    [Fact]
    public void TryClaim_RejectsNotYetDueAndExhaustedJobs()
    {
        var notDue = NewJob(NowUtc.AddSeconds(1));
        var exhausted = NewJob(NowUtc);
        exhausted.AttemptCount = 3;

        Assert.False(notDue.TryClaim(NowUtc, Guid.NewGuid(), TimeSpan.FromMinutes(1), 3));
        Assert.False(exhausted.TryClaim(NowUtc, Guid.NewGuid(), TimeSpan.FromMinutes(1), 3));
    }

    [Fact]
    public void ExpiredLease_IsRecoveredAndCanBeClaimedWithANewLease()
    {
        var job = NewJob(NowUtc);
        var oldLease = Guid.NewGuid();
        Assert.True(job.TryClaim(NowUtc, oldLease, TimeSpan.FromMinutes(1), 3));
        var expiredAt = NowUtc.AddMinutes(1);
        var retryAt = expiredAt.AddSeconds(30);

        Assert.True(job.TryRecoverExpiredLease(expiredAt, 3, retryAt));

        Assert.Equal(SupplierIdentityDocumentScanJobStatus.RetryScheduled, job.Status);
        Assert.Equal("LeaseExpired", job.LastFailureCode);
        Assert.Null(job.LeaseId);
        Assert.Null(job.LeaseExpiresAtUtc);
        Assert.Equal(retryAt, job.NextAttemptAtUtc);
        var newLease = Guid.NewGuid();
        Assert.True(job.TryClaim(retryAt, newLease, TimeSpan.FromMinutes(1), 3));
        Assert.False(job.TryComplete(oldLease, retryAt.AddSeconds(1)));
        Assert.Equal(newLease, job.LeaseId);
    }

    [Fact]
    public void CurrentLease_CanCompleteAndClearsLeaseFields()
    {
        var job = NewJob(NowUtc);
        var lease = Guid.NewGuid();
        Assert.True(job.TryClaim(NowUtc, lease, TimeSpan.FromMinutes(1), 3));

        Assert.True(job.TryComplete(lease, NowUtc.AddSeconds(1)));

        Assert.Equal(SupplierIdentityDocumentScanJobStatus.Completed, job.Status);
        Assert.Null(job.LeaseId);
        Assert.Null(job.LeaseExpiresAtUtc);
    }

    [Fact]
    public void StaleOrExpiredLeaseCannotUpdateJobState()
    {
        var job = NewJob(NowUtc);
        var currentLease = Guid.NewGuid();
        Assert.True(job.TryClaim(NowUtc, currentLease, TimeSpan.FromMinutes(1), 3));

        Assert.False(job.TryComplete(Guid.NewGuid(), NowUtc.AddSeconds(1)));
        Assert.False(job.TryRecordFailure(
            Guid.NewGuid(),
            NowUtc.AddSeconds(1),
            SupplierIdentityDocumentScanJobFailureCode.ScannerUnavailable,
            transient: true,
            maximumAttempts: 3,
            retryAtUtc: NowUtc.AddSeconds(31)));
        Assert.False(job.TryComplete(currentLease, NowUtc.AddMinutes(1)));
        Assert.Equal(SupplierIdentityDocumentScanJobStatus.Leased, job.Status);
        Assert.Equal(currentLease, job.LeaseId);
    }

    [Fact]
    public void TransientFailure_SchedulesBoundedExponentialRetry()
    {
        var options = new SupplierIdentityDocumentScanJobOptions
        {
            InitialRetryDelay = TimeSpan.FromSeconds(30),
            MaximumRetryDelay = TimeSpan.FromMinutes(1)
        };
        var job = NewJob(NowUtc);
        var lease = Guid.NewGuid();
        Assert.True(job.TryClaim(NowUtc, lease, TimeSpan.FromMinutes(1), 3));

        var failureTime = NowUtc.AddSeconds(1);
        var retryAt = failureTime.Add(options.GetRetryDelay(job.AttemptCount));
        Assert.True(job.TryRecordFailure(
            lease,
            failureTime,
            SupplierIdentityDocumentScanJobFailureCode.ScannerTimeout,
            transient: true,
            maximumAttempts: 3,
            retryAtUtc: retryAt));

        Assert.Equal(SupplierIdentityDocumentScanJobStatus.RetryScheduled, job.Status);
        Assert.Equal("ScannerTimeout", job.LastFailureCode);
        Assert.Equal(NowUtc.AddSeconds(31), job.NextAttemptAtUtc);
        Assert.Equal(TimeSpan.FromSeconds(30), options.GetRetryDelay(1));
        Assert.Equal(TimeSpan.FromMinutes(1), options.GetRetryDelay(2));
        Assert.Equal(TimeSpan.FromMinutes(1), options.GetRetryDelay(10));
    }

    [Fact]
    public void ExhaustedTransientFailuresMoveToManualReviewAndLeaveDocumentPending()
    {
        var job = NewJob(NowUtc);
        var document = new SupplierIdentityDocument
        {
            SupplierId = 7,
            DocumentType = SupplierIdentityDocumentType.NicFront,
            StorageKey = "synthetic/key",
            DetectedContentType = "image/png",
            SizeBytes = 42,
            UploadedAtUtc = NowUtc
        };
        job.SupplierIdentityDocument = document;
        var retryOptions = new SupplierIdentityDocumentScanJobOptions();

        for (var attempt = 1; attempt <= retryOptions.MaximumAttempts; attempt++)
        {
            var claimTime = job.NextAttemptAtUtc;
            var lease = Guid.NewGuid();
            Assert.True(job.TryClaim(claimTime, lease, retryOptions.LeaseDuration, retryOptions.MaximumAttempts));
            var failureTime = claimTime.AddSeconds(1);
            var retryAt = failureTime.Add(retryOptions.GetRetryDelay(attempt));

            Assert.True(job.TryRecordFailure(
                lease,
                failureTime,
                SupplierIdentityDocumentScanJobFailureCode.ScannerUnavailable,
                transient: true,
                retryOptions.MaximumAttempts,
                retryAt));

            if (attempt < retryOptions.MaximumAttempts)
            {
                Assert.Equal(SupplierIdentityDocumentScanJobStatus.RetryScheduled, job.Status);
            }
        }

        Assert.Equal(SupplierIdentityDocumentScanJobStatus.ManualReview, job.Status);
        Assert.Equal("ScannerUnavailable", job.LastFailureCode);
        Assert.Null(job.LeaseId);
        Assert.Equal(SupplierIdentityDocumentScanStatus.Pending, document.ScanStatus);
    }

    [Fact]
    public void PermanentFailure_MovesDirectlyToManualReviewWithSafeCode()
    {
        var job = NewJob(NowUtc);
        var lease = Guid.NewGuid();
        Assert.True(job.TryClaim(NowUtc, lease, TimeSpan.FromMinutes(1), 3));

        Assert.True(job.TryRecordFailure(
            lease,
            NowUtc.AddSeconds(1),
            SupplierIdentityDocumentScanJobFailureCode.MalwareDetected,
            transient: false,
            maximumAttempts: 3,
            retryAtUtc: NowUtc.AddSeconds(31)));

        Assert.Equal(SupplierIdentityDocumentScanJobStatus.ManualReview, job.Status);
        Assert.Equal("MalwareDetected", job.LastFailureCode);
    }

    [Fact]
    public void ExpiredLeaseAtMaximumAttempts_MovesToManualReview()
    {
        var job = NewJob(NowUtc);
        var lease = Guid.NewGuid();
        Assert.True(job.TryClaim(NowUtc, lease, TimeSpan.FromMinutes(1), 1));

        Assert.True(job.TryRecoverExpiredLease(
            NowUtc.AddMinutes(1),
            maximumAttempts: 1,
            retryAtUtc: NowUtc.AddMinutes(1).AddSeconds(30)));

        Assert.Equal(SupplierIdentityDocumentScanJobStatus.ManualReview, job.Status);
        Assert.Equal("LeaseExpired", job.LastFailureCode);
        Assert.Null(job.LeaseId);
    }

    [Fact]
    public async Task PersistOnce_MapsConcurrencyConflictWithoutRetry()
    {
        var calls = 0;
        var detached = false;

        var saved = await SupplierIdentityDocumentScanJobRepository.PersistOnceAsync(
            () =>
            {
                calls++;
                throw new DbUpdateConcurrencyException("synthetic conflict");
            },
            () => detached = true);

        Assert.False(saved);
        Assert.Equal(1, calls);
        Assert.True(detached);
    }

    [Fact]
    public async Task RepositoryMethods_HonorCancellationBeforeDatabaseWork()
    {
        using var dbContext = CreateModelOnlyContext();
        var repository = new SupplierIdentityDocumentScanJobRepository(
            dbContext,
            Options.Create(new SupplierIdentityDocumentScanJobOptions()),
            TimeProvider.System);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            repository.GetDueJobIdsAsync(NowUtc, cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            repository.TryClaimDueJobAsync(1, NowUtc, cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            repository.RecoverExpiredLeasesAsync(NowUtc, cancellation.Token));
    }

    [Fact]
    public void RetryOptions_UseThreeAttemptsAndRejectUnboundedConfiguration()
    {
        var defaults = new SupplierIdentityDocumentScanJobOptions();

        Assert.Equal(3, defaults.MaximumAttempts);
        Assert.True(SupplierIdentityDocumentScanJobOptions.IsValid(defaults));
        Assert.False(SupplierIdentityDocumentScanJobOptions.IsValid(
            new SupplierIdentityDocumentScanJobOptions { MaximumAttempts = int.MaxValue }));
        Assert.False(SupplierIdentityDocumentScanJobOptions.IsValid(
            new SupplierIdentityDocumentScanJobOptions
            {
                InitialRetryDelay = TimeSpan.FromMinutes(2),
                MaximumRetryDelay = TimeSpan.FromMinutes(1)
            }));
    }

    private static SupplierIdentityDocumentScanJob NewJob(DateTime nextAttemptAtUtc)
        => new()
        {
            SupplierIdentityDocumentId = 123,
            NextAttemptAtUtc = nextAttemptAtUtc
        };

    private static ApplicationDbContext CreateModelOnlyContext()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer("Server=localhost;Database=NotAccessed;Integrated Security=true")
            .Options;
        return new ApplicationDbContext(options);
    }
}
