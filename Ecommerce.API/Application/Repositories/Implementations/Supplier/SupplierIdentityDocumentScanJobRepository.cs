using Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Ecommerce_Backend.Infrastructure.ExternalServices.MalwareScanning;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using System.Data;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Supplier;

public sealed class SupplierIdentityDocumentScanJobRepository : ISupplierIdentityDocumentScanJobRepository
{
    private readonly ApplicationDbContext _dbContext;
    private readonly SupplierIdentityDocumentScanJobOptions _options;
    private readonly TimeProvider _timeProvider;

    public SupplierIdentityDocumentScanJobRepository(
        ApplicationDbContext dbContext,
        Microsoft.Extensions.Options.IOptions<SupplierIdentityDocumentScanJobOptions> options,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _dbContext = dbContext;
        _options = options.Value;
        _timeProvider = timeProvider;
    }

    public Task AddRangeAsync(
        IEnumerable<SupplierIdentityDocumentScanJob> scanJobs,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scanJobs);
        cancellationToken.ThrowIfCancellationRequested();
        return _dbContext.Set<SupplierIdentityDocumentScanJob>().AddRangeAsync(scanJobs, cancellationToken);
    }

    public async Task<int> ReconcileLegacyPendingDocumentsAsync(
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        EnsureUtc(nowUtc);
        cancellationToken.ThrowIfCancellationRequested();

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);
        var maximumBytes = Ecommerce_Backend.Infrastructure.ExternalServices.FileValidation
            .SupplierIdentityDocumentContentValidator.MaximumFileBytes;
        var candidates = await _dbContext.Set<SupplierIdentityDocument>().FromSqlInterpolated($"""
            SELECT TOP ({_options.BatchSize}) [document].*
            FROM [dbo].[SupplierIdentityDocument] AS [document] WITH (UPDLOCK, HOLDLOCK, ROWLOCK)
            WHERE [document].[ScanStatus] = {(int)SupplierIdentityDocumentScanStatus.Pending}
              AND NOT EXISTS (
                  SELECT 1 FROM [dbo].[SupplierIdentityDocumentScanJob] AS [job] WITH (UPDLOCK, HOLDLOCK)
                  WHERE [job].[SupplierIdentityDocumentId] = [document].[Id])
              AND EXISTS (
                  SELECT 1
                  FROM [dbo].[SupplierRegistrationOperationDocument] AS [trusted]
                  INNER JOIN [dbo].[SupplierRegistrationOperation] AS [operation]
                    ON [operation].[Id] = [trusted].[OperationId]
                  WHERE [operation].[Status] = {(int)SupplierRegistrationOperationStatus.Committed}
                    AND [operation].[SupplierId] = [document].[SupplierId]
                    AND [trusted].[DocumentType] = [document].[DocumentType]
                    AND [trusted].[StorageKey] = [document].[StorageKey]
                    AND [trusted].[ContentLengthBytes] = [document].[SizeBytes]
                    AND [trusted].[DetectedContentType] = [document].[DetectedContentType]
                    AND [trusted].[CompletedAtUtc] = [document].[UploadedAtUtc]
                    AND [trusted].[ContentSha256] IS NOT NULL
                    AND DATALENGTH([trusted].[ContentSha256]) = 128
                    AND [trusted].[ContentSha256] COLLATE Latin1_General_100_BIN2 NOT LIKE N'%[^0-9a-f]%'
                    AND [trusted].[ContentLengthBytes] BETWEEN 1 AND {maximumBytes}
                    AND ([trusted].[DetectedContentType] COLLATE Latin1_General_100_BIN2 = N'image/jpeg'
                         OR [trusted].[DetectedContentType] COLLATE Latin1_General_100_BIN2 = N'image/png')
                    AND (SELECT COUNT(*)
                         FROM [dbo].[SupplierRegistrationOperationDocument] AS [pair]
                         WHERE [pair].[OperationId] = [operation].[Id]
                           AND [pair].[DocumentType] IN (1, 2)
                           AND [pair].[ContentLengthBytes] BETWEEN 1 AND {maximumBytes}
                           AND [pair].[ContentSha256] IS NOT NULL
                           AND DATALENGTH([pair].[ContentSha256]) = 128
                           AND [pair].[ContentSha256] COLLATE Latin1_General_100_BIN2 NOT LIKE N'%[^0-9a-f]%'
                           AND [pair].[CompletedAtUtc] IS NOT NULL
                           AND ([pair].[DetectedContentType] COLLATE Latin1_General_100_BIN2 = N'image/jpeg'
                                OR [pair].[DetectedContentType] COLLATE Latin1_General_100_BIN2 = N'image/png')) = 2
                    AND EXISTS (SELECT 1 FROM [dbo].[SupplierRegistrationOperationDocument] AS [front]
                                WHERE [front].[OperationId] = [operation].[Id] AND [front].[DocumentType] = 1)
                    AND EXISTS (SELECT 1 FROM [dbo].[SupplierRegistrationOperationDocument] AS [back]
                                WHERE [back].[OperationId] = [operation].[Id] AND [back].[DocumentType] = 2)
                    AND ([document].[ContentSha256] IS NULL
                         OR [document].[ContentSha256] COLLATE Latin1_General_100_BIN2 = [trusted].[ContentSha256] COLLATE Latin1_General_100_BIN2))
            ORDER BY [document].[Id]
            """).AsTracking().ToListAsync(cancellationToken);

        if (candidates.Count == 0)
        {
            await transaction.CommitAsync(cancellationToken);
            return 0;
        }

        var keys = candidates.Select(document => document.StorageKey).Distinct().ToArray();
        var trustedMetadata = await (
            from metadata in _dbContext.Set<SupplierRegistrationOperationDocument>().AsNoTracking()
            join operation in _dbContext.Set<SupplierRegistrationOperation>().AsNoTracking()
                on metadata.OperationId equals operation.Id
            where operation.Status == SupplierRegistrationOperationStatus.Committed
                && operation.SupplierId != null
                && keys.Contains(metadata.StorageKey)
            select new
            {
                SupplierId = operation.SupplierId!.Value,
                metadata.DocumentType,
                metadata.StorageKey,
                metadata.ContentSha256,
                metadata.ContentLengthBytes,
                metadata.DetectedContentType,
                metadata.CompletedAtUtc
            }).ToListAsync(cancellationToken);

        var jobs = new List<SupplierIdentityDocumentScanJob>(candidates.Count);
        foreach (var document in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var matches = trustedMetadata.Where(metadata => metadata.SupplierId == document.SupplierId
                    && metadata.DocumentType == document.DocumentType
                    && string.Equals(metadata.StorageKey, document.StorageKey, StringComparison.Ordinal)
                    && metadata.ContentLengthBytes == document.SizeBytes
                    && string.Equals(metadata.DetectedContentType, document.DetectedContentType, StringComparison.Ordinal)
                    && metadata.CompletedAtUtc == document.UploadedAtUtc
                    && metadata.ContentSha256 is { Length: 64 })
                .ToArray();
            if (matches.Length != 1)
            {
                continue;
            }

            var trustedHash = matches[0].ContentSha256!;
            if (document.ContentSha256 is not null
                && !string.Equals(document.ContentSha256, trustedHash, StringComparison.Ordinal))
            {
                continue;
            }

            document.ContentSha256 ??= trustedHash;
            jobs.Add(new SupplierIdentityDocumentScanJob
            {
                SupplierIdentityDocumentId = document.Id,
                SupplierIdentityDocument = document,
                NextAttemptAtUtc = nowUtc
            });
        }

        if (jobs.Count > 0)
        {
            await _dbContext.Set<SupplierIdentityDocumentScanJob>().AddRangeAsync(jobs, cancellationToken);
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return jobs.Count;
    }

    public async Task<IReadOnlyList<int>> GetDueJobIdsAsync(
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        EnsureUtc(nowUtc);
        cancellationToken.ThrowIfCancellationRequested();

        return await BuildDueJobIdsQuery(
                _dbContext.Set<SupplierIdentityDocumentScanJob>(),
                nowUtc,
                _options.MaximumAttempts,
                _options.BatchSize)
            .ToListAsync(cancellationToken);
    }

    public async Task<SupplierIdentityDocumentScanJobClaimResult> TryClaimDueJobAsync(
        int scanJobId,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        EnsureUtc(nowUtc);
        cancellationToken.ThrowIfCancellationRequested();
        var job = await _dbContext.Set<SupplierIdentityDocumentScanJob>()
            .AsTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == scanJobId, cancellationToken);

        if (job is null)
        {
            return new(SupplierIdentityDocumentScanJobClaimStatus.NotFound, null);
        }

        var leaseId = Guid.NewGuid();
        if (!job.TryClaim(nowUtc, leaseId, _options.LeaseDuration, _options.MaximumAttempts))
        {
            return new(SupplierIdentityDocumentScanJobClaimStatus.NotDue, null);
        }

        if (!await PersistOnceAsync(
                () => _dbContext.SaveChangesAsync(cancellationToken),
                () => Detach(job)))
        {
            return new(SupplierIdentityDocumentScanJobClaimStatus.ConcurrencyConflict, null);
        }

        var lease = new SupplierIdentityDocumentScanJobLease(
            job.Id,
            job.SupplierIdentityDocumentId,
            job.AttemptCount,
            job.LeaseId!.Value,
            job.LeaseExpiresAtUtc!.Value,
            job.RowVersion.ToArray());
        return new(SupplierIdentityDocumentScanJobClaimStatus.Claimed, lease);
    }

    public async Task<SupplierIdentityDocumentScanJobRecoveryResult> RecoverExpiredLeasesAsync(
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        EnsureUtc(nowUtc);
        cancellationToken.ThrowIfCancellationRequested();
        var expiredJobs = await _dbContext.Set<SupplierIdentityDocumentScanJob>()
            .AsTracking()
            .Where(job => job.Status == SupplierIdentityDocumentScanJobStatus.Leased
                && job.LeaseExpiresAtUtc <= nowUtc)
            .OrderBy(job => job.LeaseExpiresAtUtc)
            .ThenBy(job => job.Id)
            .Take(_options.BatchSize)
            .ToListAsync(cancellationToken);

        var recovered = 0;
        var conflicts = 0;
        foreach (var job in expiredJobs)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var retryAtUtc = AddDelay(nowUtc, _options.GetRetryDelay(Math.Max(1, job.AttemptCount)));
            if (!job.TryRecoverExpiredLease(nowUtc, _options.MaximumAttempts, retryAtUtc))
            {
                continue;
            }

            if (await PersistOnceAsync(
                    () => _dbContext.SaveChangesAsync(cancellationToken),
                    () => Detach(job)))
            {
                recovered++;
            }
            else
            {
                conflicts++;
            }
        }

        return new SupplierIdentityDocumentScanJobRecoveryResult(recovered, conflicts);
    }

    public async Task<SupplierIdentityDocumentScanJobMutationOutcome> CompleteAsync(
        int scanJobId,
        Guid leaseId,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        var job = await GetTrackedJobAsync(scanJobId, nowUtc, cancellationToken);
        if (job is null)
        {
            return SupplierIdentityDocumentScanJobMutationOutcome.NotFound;
        }

        if (!job.TryComplete(leaseId, nowUtc))
        {
            return SupplierIdentityDocumentScanJobMutationOutcome.LeaseNotOwned;
        }

        return await PersistMutationAsync(job, cancellationToken);
    }

    public Task<bool> OwnsActiveLeaseAsync(
        int scanJobId,
        int supplierIdentityDocumentId,
        Guid leaseId,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        EnsureUtc(nowUtc);
        cancellationToken.ThrowIfCancellationRequested();
        if (scanJobId <= 0 || supplierIdentityDocumentId <= 0 || leaseId == Guid.Empty)
        {
            return Task.FromResult(false);
        }

        return _dbContext.Set<SupplierIdentityDocumentScanJob>().AsNoTracking().AnyAsync(job =>
            job.Id == scanJobId
            && job.SupplierIdentityDocumentId == supplierIdentityDocumentId
            && job.Status == SupplierIdentityDocumentScanJobStatus.Leased
            && job.LeaseId == leaseId
            && job.LeaseExpiresAtUtc > nowUtc,
            cancellationToken);
    }

    public async Task<SupplierIdentityDocumentScanFinalizationOutcome> FinalizeCleanScanAsync(
        int scanJobId,
        SupplierIdentityDocument expectedDocument,
        Guid leaseId,
        Func<CancellationToken, Task<SupplierIdentityDocumentScanPromotionDecision>> promoteAndVerifyFinalContent,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expectedDocument);
        ArgumentNullException.ThrowIfNull(promoteAndVerifyFinalContent);
        if (scanJobId <= 0 || expectedDocument.Id <= 0 || leaseId == Guid.Empty)
        {
            return SupplierIdentityDocumentScanFinalizationOutcome.LeaseNotOwned;
        }

        cancellationToken.ThrowIfCancellationRequested();
        IDbContextTransaction? transaction = null;
        SupplierIdentityDocumentScanJob? job = null;
        SupplierIdentityDocument? document = null;
        var originalDocumentStatus = SupplierIdentityDocumentScanStatus.Pending;
        var committed = false;
        try
        {
            transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
            job = await LoadLockedJobAsync(scanJobId, cancellationToken);
            if (job is null)
            {
                return SupplierIdentityDocumentScanFinalizationOutcome.NotFound;
            }

            var nowUtc = UtcNow();
            if (job.SupplierIdentityDocumentId != expectedDocument.Id)
            {
                return SupplierIdentityDocumentScanFinalizationOutcome.DocumentMismatch;
            }

            // Renewal is held under the job-row update lock. No other worker can supersede
            // this lease until promotion and the final database transaction finish.
            if (!job.TryRenewLease(leaseId, nowUtc, _options.LeaseDuration))
            {
                return SupplierIdentityDocumentScanFinalizationOutcome.LeaseNotOwned;
            }

            document = await LoadLockedDocumentAsync(expectedDocument.Id, cancellationToken);
            if (document is null)
            {
                return SupplierIdentityDocumentScanFinalizationOutcome.NotFound;
            }

            originalDocumentStatus = document.ScanStatus;
            if (!HasSameTrustedMetadata(document, expectedDocument))
            {
                return SupplierIdentityDocumentScanFinalizationOutcome.DocumentMismatch;
            }

            if (document.ScanStatus != SupplierIdentityDocumentScanStatus.Pending)
            {
                return SupplierIdentityDocumentScanFinalizationOutcome.DocumentNotPending;
            }

            var promotionDecision = await promoteAndVerifyFinalContent(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            var finalizedAtUtc = UtcNow();
            SupplierIdentityDocumentScanFinalizationOutcome outcome;
            switch (promotionDecision)
            {
                case SupplierIdentityDocumentScanPromotionDecision.Verified:
                    if (!job.TryComplete(leaseId, finalizedAtUtc))
                    {
                        return SupplierIdentityDocumentScanFinalizationOutcome.LeaseNotOwned;
                    }

                    document.ScanStatus = SupplierIdentityDocumentScanStatus.Passed;
                    outcome = SupplierIdentityDocumentScanFinalizationOutcome.Completed;
                    break;

                case SupplierIdentityDocumentScanPromotionDecision.IntegrityMismatch:
                    if (!job.TryMoveToManualReview(
                            leaseId,
                            finalizedAtUtc,
                            SupplierIdentityDocumentScanJobFailureCode.DocumentIntegrityMismatch))
                    {
                        return SupplierIdentityDocumentScanFinalizationOutcome.LeaseNotOwned;
                    }

                    document.ScanStatus = SupplierIdentityDocumentScanStatus.Failed;
                    outcome = SupplierIdentityDocumentScanFinalizationOutcome.DocumentFailed;
                    break;

                case SupplierIdentityDocumentScanPromotionDecision.StorageAmbiguous:
                    if (!job.TryMoveToManualReview(
                            leaseId,
                            finalizedAtUtc,
                            SupplierIdentityDocumentScanJobFailureCode.StorageStateAmbiguous))
                    {
                        return SupplierIdentityDocumentScanFinalizationOutcome.LeaseNotOwned;
                    }

                    outcome = SupplierIdentityDocumentScanFinalizationOutcome.ManualReview;
                    break;

                case SupplierIdentityDocumentScanPromotionDecision.PromotionFailed:
                    return SupplierIdentityDocumentScanFinalizationOutcome.PromotionFailed;

                default:
                    if (!job.TryMoveToManualReview(
                            leaseId,
                            finalizedAtUtc,
                            SupplierIdentityDocumentScanJobFailureCode.StorageStateAmbiguous))
                    {
                        return SupplierIdentityDocumentScanFinalizationOutcome.LeaseNotOwned;
                    }

                    outcome = SupplierIdentityDocumentScanFinalizationOutcome.ManualReview;
                    break;
            }

            await _dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            committed = true;
            return outcome;
        }
        catch (DbUpdateConcurrencyException)
        {
            return SupplierIdentityDocumentScanFinalizationOutcome.ConcurrencyConflict;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return SupplierIdentityDocumentScanFinalizationOutcome.PersistenceFailure;
        }
        finally
        {
            if (!committed && transaction is not null)
            {
                try
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                }
                catch (Exception)
                {
                    // Keep storage and provider details out of errors and logs.
                }

                if (job is not null)
                {
                    Detach(job);
                }

                if (document is not null)
                {
                    document.ScanStatus = originalDocumentStatus;
                    Detach(document);
                }
            }

            if (transaction is not null)
            {
                await transaction.DisposeAsync();
            }
        }
    }

    public async Task<SupplierIdentityDocumentScanFinalizationOutcome> FailDocumentAsync(
        int scanJobId,
        SupplierIdentityDocument expectedDocument,
        Guid leaseId,
        SupplierIdentityDocumentScanJobFailureCode failureCode,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expectedDocument);
        if (scanJobId <= 0 || expectedDocument.Id <= 0 || leaseId == Guid.Empty
            || failureCode is not (SupplierIdentityDocumentScanJobFailureCode.MalwareDetected
                or SupplierIdentityDocumentScanJobFailureCode.DocumentIntegrityMismatch))
        {
            return SupplierIdentityDocumentScanFinalizationOutcome.LeaseNotOwned;
        }

        cancellationToken.ThrowIfCancellationRequested();
        IDbContextTransaction? transaction = null;
        SupplierIdentityDocumentScanJob? job = null;
        SupplierIdentityDocument? document = null;
        var originalDocumentStatus = SupplierIdentityDocumentScanStatus.Pending;
        var committed = false;
        try
        {
            transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
            job = await LoadLockedJobAsync(scanJobId, cancellationToken);
            if (job is null)
            {
                return SupplierIdentityDocumentScanFinalizationOutcome.NotFound;
            }

            var nowUtc = UtcNow();
            if (job.SupplierIdentityDocumentId != expectedDocument.Id)
            {
                return SupplierIdentityDocumentScanFinalizationOutcome.DocumentMismatch;
            }

            if (!job.TryMoveToManualReview(leaseId, nowUtc, failureCode))
            {
                return SupplierIdentityDocumentScanFinalizationOutcome.LeaseNotOwned;
            }

            document = await LoadLockedDocumentAsync(expectedDocument.Id, cancellationToken);
            if (document is null)
            {
                return SupplierIdentityDocumentScanFinalizationOutcome.NotFound;
            }

            originalDocumentStatus = document.ScanStatus;
            if (!HasSameTrustedMetadata(document, expectedDocument))
            {
                return SupplierIdentityDocumentScanFinalizationOutcome.DocumentMismatch;
            }

            if (document.ScanStatus != SupplierIdentityDocumentScanStatus.Pending)
            {
                return SupplierIdentityDocumentScanFinalizationOutcome.DocumentNotPending;
            }

            document.ScanStatus = SupplierIdentityDocumentScanStatus.Failed;
            await _dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            committed = true;
            return SupplierIdentityDocumentScanFinalizationOutcome.DocumentFailed;
        }
        catch (DbUpdateConcurrencyException)
        {
            return SupplierIdentityDocumentScanFinalizationOutcome.ConcurrencyConflict;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return SupplierIdentityDocumentScanFinalizationOutcome.PersistenceFailure;
        }
        finally
        {
            if (!committed && transaction is not null)
            {
                try
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                }
                catch (Exception)
                {
                    // Keep provider details out of errors and logs.
                }

                if (job is not null)
                {
                    Detach(job);
                }

                if (document is not null)
                {
                    document.ScanStatus = originalDocumentStatus;
                    Detach(document);
                }
            }

            if (transaction is not null)
            {
                await transaction.DisposeAsync();
            }
        }
    }

    public async Task<SupplierIdentityDocumentScanJobMutationOutcome> RecordFailureAsync(
        int scanJobId,
        Guid leaseId,
        DateTime nowUtc,
        SupplierIdentityDocumentScanJobFailureCode failureCode,
        bool transient,
        CancellationToken cancellationToken)
    {
        var job = await GetTrackedJobAsync(scanJobId, nowUtc, cancellationToken);
        if (job is null)
        {
            return SupplierIdentityDocumentScanJobMutationOutcome.NotFound;
        }

        var retryAtUtc = AddDelay(nowUtc, _options.GetRetryDelay(Math.Max(1, job.AttemptCount)));
        if (!job.TryRecordFailure(
                leaseId,
                nowUtc,
                failureCode,
                transient,
                _options.MaximumAttempts,
                retryAtUtc))
        {
            return SupplierIdentityDocumentScanJobMutationOutcome.LeaseNotOwned;
        }

        return await PersistMutationAsync(
            job,
            cancellationToken,
            job.Status == SupplierIdentityDocumentScanJobStatus.ManualReview
                ? SupplierIdentityDocumentScanJobMutationOutcome.ManualReview
                : SupplierIdentityDocumentScanJobMutationOutcome.Updated);
    }

    internal static IQueryable<int> BuildDueJobIdsQuery(
        IQueryable<SupplierIdentityDocumentScanJob> jobs,
        DateTime nowUtc,
        int maximumAttempts,
        int batchSize)
        => jobs.AsNoTracking()
            .Where(job => (job.Status == SupplierIdentityDocumentScanJobStatus.Queued
                    || job.Status == SupplierIdentityDocumentScanJobStatus.RetryScheduled)
                && job.NextAttemptAtUtc <= nowUtc
                && job.AttemptCount < maximumAttempts)
            .OrderBy(job => job.NextAttemptAtUtc)
            .ThenBy(job => job.Id)
            .Select(job => job.Id)
            .Take(batchSize);

    internal static async Task<bool> PersistOnceAsync(
        Func<Task<int>> saveChanges,
        Action detachOnConflict)
    {
        try
        {
            await saveChanges();
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            detachOnConflict();
            return false;
        }
    }

    private async Task<SupplierIdentityDocumentScanJob?> GetTrackedJobAsync(
        int scanJobId,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        EnsureUtc(nowUtc);
        cancellationToken.ThrowIfCancellationRequested();
        return await _dbContext.Set<SupplierIdentityDocumentScanJob>()
            .AsTracking()
            .SingleOrDefaultAsync(job => job.Id == scanJobId, cancellationToken);
    }

    private async Task<SupplierIdentityDocumentScanJob?> LoadLockedJobAsync(
        int scanJobId,
        CancellationToken cancellationToken)
    {
        // The lock is held until the surrounding transaction commits or rolls back.
        var job = await _dbContext.Set<SupplierIdentityDocumentScanJob>()
            .FromSqlInterpolated($"SELECT * FROM [dbo].[SupplierIdentityDocumentScanJob] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {scanJobId}")
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        if (job is null)
        {
            return null;
        }

        foreach (var entry in _dbContext.ChangeTracker.Entries<SupplierIdentityDocumentScanJob>()
                     .Where(entry => entry.Entity.Id == scanJobId).ToArray())
        {
            entry.State = EntityState.Detached;
        }

        _dbContext.Attach(job);
        return job;
    }

    private async Task<SupplierIdentityDocument?> LoadLockedDocumentAsync(
        int supplierIdentityDocumentId,
        CancellationToken cancellationToken)
    {
        var document = await _dbContext.Set<SupplierIdentityDocument>()
            .FromSqlInterpolated($"SELECT * FROM [dbo].[SupplierIdentityDocument] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {supplierIdentityDocumentId}")
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        if (document is null)
        {
            return null;
        }

        foreach (var entry in _dbContext.ChangeTracker.Entries<SupplierIdentityDocument>()
                     .Where(entry => entry.Entity.Id == supplierIdentityDocumentId).ToArray())
        {
            entry.State = EntityState.Detached;
        }

        _dbContext.Attach(document);
        return document;
    }

    private static bool HasSameTrustedMetadata(
        SupplierIdentityDocument current,
        SupplierIdentityDocument expected)
        => current.Id == expected.Id
            && current.SupplierId == expected.SupplierId
            && current.DocumentType == expected.DocumentType
            && string.Equals(current.StorageKey, expected.StorageKey, StringComparison.Ordinal)
            && string.Equals(current.DetectedContentType, expected.DetectedContentType, StringComparison.Ordinal)
            && current.SizeBytes == expected.SizeBytes
            && current.UploadedAtUtc == expected.UploadedAtUtc
            && string.Equals(current.ContentSha256, expected.ContentSha256, StringComparison.Ordinal);

    private DateTime UtcNow() => _timeProvider.GetUtcNow().UtcDateTime;

    private async Task<SupplierIdentityDocumentScanJobMutationOutcome> PersistMutationAsync(
        SupplierIdentityDocumentScanJob job,
        CancellationToken cancellationToken,
        SupplierIdentityDocumentScanJobMutationOutcome successOutcome = SupplierIdentityDocumentScanJobMutationOutcome.Updated)
        => await PersistOnceAsync(
                () => _dbContext.SaveChangesAsync(cancellationToken),
                () => Detach(job))
            ? successOutcome
            : SupplierIdentityDocumentScanJobMutationOutcome.ConcurrencyConflict;

    private void Detach(SupplierIdentityDocumentScanJob job)
        => _dbContext.Entry(job).State = EntityState.Detached;

    private void Detach(SupplierIdentityDocument document)
        => _dbContext.Entry(document).State = EntityState.Detached;

    private static DateTime AddDelay(DateTime nowUtc, TimeSpan delay)
    {
        EnsureUtc(nowUtc);
        return nowUtc.Add(delay);
    }

    private static void EnsureUtc(DateTime nowUtc)
    {
        if (nowUtc.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("Scan-job repository timestamps must be UTC.", nameof(nowUtc));
        }
    }
}
