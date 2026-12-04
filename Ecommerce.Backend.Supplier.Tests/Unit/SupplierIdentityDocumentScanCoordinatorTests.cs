using System.Security.Cryptography;
using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;
using Ecommerce_Backend.Application.Services.Implementations.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class SupplierIdentityDocumentScanCoordinatorTests
{
    private static readonly DateTime NowUtc = new(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task CleanScan_PromotesVerifiedBytesAndCompletesDocumentAndJobTogether()
    {
        var fixture = new CoordinatorFixture();

        var result = await fixture.Coordinator.ProcessAsync(fixture.Lease, CancellationToken.None);

        Assert.Equal(SupplierIdentityDocumentScanCoordinatorOutcome.Completed, result.Outcome);
        Assert.Equal(SupplierIdentityDocumentScanStatus.Passed, fixture.Document.ScanStatus);
        Assert.Equal(SupplierIdentityDocumentScanJobStatus.Completed, fixture.Repository.JobStatus);
        Assert.Equal(1, fixture.Scanner.Calls);
        Assert.Equal(fixture.Content, fixture.Scanner.ScannedContent);
        Assert.Equal(fixture.Content, fixture.Storage.FinalContent);
        Assert.Null(fixture.Storage.StagedContent);
        Assert.Equal(1, fixture.Repository.FinalizationCalls);
    }

    [Fact]
    public async Task InfectedContent_FailsDocumentWithoutPromotion()
    {
        var fixture = new CoordinatorFixture();
        fixture.Scanner.Result = new SupplierDocumentMalwareScanResult
        {
            Verdict = SupplierDocumentMalwareScanVerdict.Infected,
            FailureCode = "raw finding must not be persisted"
        };

        var result = await fixture.Coordinator.ProcessAsync(fixture.Lease, CancellationToken.None);

        Assert.Equal(SupplierIdentityDocumentScanCoordinatorOutcome.DocumentFailed, result.Outcome);
        Assert.Equal(SupplierIdentityDocumentScanJobFailureCode.MalwareDetected, result.FailureCode);
        Assert.Equal(SupplierIdentityDocumentScanStatus.Failed, fixture.Document.ScanStatus);
        Assert.Equal(SupplierIdentityDocumentScanJobStatus.ManualReview, fixture.Repository.JobStatus);
        Assert.Equal("MalwareDetected", fixture.Repository.LastFailureCode);
        Assert.Null(fixture.Storage.FinalContent);
        Assert.NotNull(fixture.Storage.StagedContent);
    }

    [Theory]
    [InlineData(SupplierDocumentMalwareScanVerdict.Unavailable)]
    [InlineData(SupplierDocumentMalwareScanVerdict.Indeterminate)]
    public async Task UnavailableOrIndeterminateScanner_KeepsDocumentPendingAndSchedulesRetry(
        SupplierDocumentMalwareScanVerdict verdict)
    {
        var fixture = new CoordinatorFixture();
        fixture.Scanner.Result = new SupplierDocumentMalwareScanResult
        {
            Verdict = verdict,
            FailureCode = "ScannerUnavailable"
        };

        var result = await fixture.Coordinator.ProcessAsync(fixture.Lease, CancellationToken.None);

        Assert.Equal(SupplierIdentityDocumentScanCoordinatorOutcome.RetryScheduled, result.Outcome);
        Assert.Equal(SupplierIdentityDocumentScanStatus.Pending, fixture.Document.ScanStatus);
        Assert.True(fixture.Repository.LastFailureTransient);
        Assert.Equal("ScannerUnavailable", fixture.Repository.LastFailureCode);
        Assert.Null(fixture.Storage.FinalContent);
    }

    [Theory]
    [InlineData("hash")]
    [InlineData("size")]
    [InlineData("mime")]
    public async Task TrustedMetadataMismatch_FailsClosed(string mismatch)
    {
        var fixture = new CoordinatorFixture();
        switch (mismatch)
        {
            case "hash": fixture.Document.ContentSha256 = new string('0', 64); break;
            case "size": fixture.Document.SizeBytes++; break;
            case "mime": fixture.Document.DetectedContentType = "image/jpeg"; break;
        }

        var result = await fixture.Coordinator.ProcessAsync(fixture.Lease, CancellationToken.None);

        Assert.Equal(SupplierIdentityDocumentScanCoordinatorOutcome.DocumentFailed, result.Outcome);
        Assert.Equal(SupplierIdentityDocumentScanJobFailureCode.DocumentIntegrityMismatch, result.FailureCode);
        Assert.Equal(SupplierIdentityDocumentScanStatus.Failed, fixture.Document.ScanStatus);
        Assert.Equal(0, fixture.Scanner.Calls);
        Assert.Null(fixture.Storage.FinalContent);
    }

    [Fact]
    public async Task MissingTrustedMetadata_FailsClosedWithoutScanning()
    {
        var fixture = new CoordinatorFixture();
        fixture.Document.ContentSha256 = null;

        var result = await fixture.Coordinator.ProcessAsync(fixture.Lease, CancellationToken.None);

        Assert.Equal(SupplierIdentityDocumentScanCoordinatorOutcome.DocumentFailed, result.Outcome);
        Assert.Equal(SupplierIdentityDocumentScanStatus.Failed, fixture.Document.ScanStatus);
        Assert.Equal(0, fixture.Scanner.Calls);
    }

    [Fact]
    public async Task ExpiredOrSupersededLease_IsRejectedBeforeStorageRead()
    {
        var fixture = new CoordinatorFixture();
        fixture.Repository.OwnsLease = false;

        var result = await fixture.Coordinator.ProcessAsync(fixture.Lease, CancellationToken.None);

        Assert.Equal(SupplierIdentityDocumentScanCoordinatorOutcome.LeaseLost, result.Outcome);
        Assert.Equal(0, fixture.Storage.OpenCalls);
        Assert.Equal(0, fixture.Scanner.Calls);
        Assert.Equal(SupplierIdentityDocumentScanStatus.Pending, fixture.Document.ScanStatus);
    }

    [Fact]
    public async Task PromotionFailure_UsesRetryHandlingAndKeepsDocumentPending()
    {
        var fixture = new CoordinatorFixture();
        fixture.Storage.FailPromotion = true;

        var result = await fixture.Coordinator.ProcessAsync(fixture.Lease, CancellationToken.None);

        Assert.Equal(SupplierIdentityDocumentScanCoordinatorOutcome.RetryScheduled, result.Outcome);
        Assert.Equal(SupplierIdentityDocumentScanJobFailureCode.StoragePromotionFailed, result.FailureCode);
        Assert.Equal(SupplierIdentityDocumentScanJobFailureCode.StoragePromotionFailed.ToString(), fixture.Repository.LastFailureCode);
        Assert.True(fixture.Repository.LastFailureTransient);
        Assert.Equal(SupplierIdentityDocumentScanStatus.Pending, fixture.Document.ScanStatus);
        Assert.Null(fixture.Storage.FinalContent);
    }

    [Fact]
    public async Task DatabaseFailureAfterPromotion_LeavesDocumentPendingAndFinalFilePrivate()
    {
        var fixture = new CoordinatorFixture { FailFinalizationAfterPromotion = true };

        var result = await fixture.Coordinator.ProcessAsync(fixture.Lease, CancellationToken.None);

        Assert.Equal(SupplierIdentityDocumentScanCoordinatorOutcome.PersistenceFailure, result.Outcome);
        Assert.Equal(SupplierIdentityDocumentScanStatus.Pending, fixture.Document.ScanStatus);
        Assert.NotNull(fixture.Storage.FinalContent);
        Assert.Null(fixture.Storage.StagedContent);
        Assert.Equal(0, fixture.Repository.CompletedJobWrites);
    }

    [Fact]
    public async Task RecoveryWithFinalOnlyContent_ValidatesAndRescansBeforePassing()
    {
        var fixture = new CoordinatorFixture();
        fixture.Storage.FinalContent = fixture.Content.ToArray();
        fixture.Storage.StagedContent = null;

        var result = await fixture.Coordinator.ProcessAsync(fixture.Lease, CancellationToken.None);

        Assert.Equal(SupplierIdentityDocumentScanCoordinatorOutcome.Completed, result.Outcome);
        Assert.Equal(1, fixture.Scanner.Calls);
        Assert.Equal(fixture.Content, fixture.Scanner.ScannedContent);
        Assert.Equal(0, fixture.Storage.PromoteCalls);
        Assert.Equal(SupplierIdentityDocumentScanStatus.Passed, fixture.Document.ScanStatus);
    }

    [Fact]
    public async Task FinalContentMismatchAfterPromotion_FailsDocumentAndDoesNotPassJob()
    {
        var fixture = new CoordinatorFixture();
        fixture.Storage.ContentToWriteOnPromotion = SyntheticJpeg();

        var result = await fixture.Coordinator.ProcessAsync(fixture.Lease, CancellationToken.None);

        Assert.Equal(SupplierIdentityDocumentScanCoordinatorOutcome.DocumentFailed, result.Outcome);
        Assert.Equal(SupplierIdentityDocumentScanStatus.Failed, fixture.Document.ScanStatus);
        Assert.Equal(SupplierIdentityDocumentScanJobStatus.ManualReview, fixture.Repository.JobStatus);
        Assert.NotNull(fixture.Storage.FinalContent);
        Assert.Equal(0, fixture.Repository.CompletedJobWrites);
    }

    [Fact]
    public async Task StagedAndFinalStorageState_GoesToManualReviewWithoutServingEitherFile()
    {
        var fixture = new CoordinatorFixture();
        fixture.Storage.FinalContent = fixture.Content.ToArray();

        var result = await fixture.Coordinator.ProcessAsync(fixture.Lease, CancellationToken.None);

        Assert.Equal(SupplierIdentityDocumentScanCoordinatorOutcome.ManualReview, result.Outcome);
        Assert.Equal(SupplierIdentityDocumentScanJobFailureCode.StorageStateAmbiguous, result.FailureCode);
        Assert.False(fixture.Repository.LastFailureTransient);
        Assert.Equal(SupplierIdentityDocumentScanStatus.Pending, fixture.Document.ScanStatus);
        Assert.Equal(0, fixture.Scanner.Calls);
    }

    [Fact]
    public async Task CancellationDuringScan_NeverFinalizesOrMarksPassed()
    {
        var fixture = new CoordinatorFixture();
        using var cancellation = new CancellationTokenSource();
        fixture.Scanner.Handler = async (_, token) =>
        {
            cancellation.Cancel();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return SupplierDocumentMalwareScanResult.Clean();
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            fixture.Coordinator.ProcessAsync(fixture.Lease, cancellation.Token));

        Assert.Equal(0, fixture.Repository.FinalizationCalls);
        Assert.Equal(SupplierIdentityDocumentScanStatus.Pending, fixture.Document.ScanStatus);
        Assert.NotNull(fixture.Storage.StagedContent);
    }

    [Fact]
    public async Task LeaseSupersededBeforeFinalization_CannotPromoteOrCommit()
    {
        var fixture = new CoordinatorFixture();
        fixture.Repository.FinalizationOverride = SupplierIdentityDocumentScanFinalizationOutcome.LeaseNotOwned;

        var result = await fixture.Coordinator.ProcessAsync(fixture.Lease, CancellationToken.None);

        Assert.Equal(SupplierIdentityDocumentScanCoordinatorOutcome.LeaseLost, result.Outcome);
        Assert.Equal(0, fixture.Storage.PromoteCalls);
        Assert.Null(fixture.Storage.FinalContent);
        Assert.Equal(SupplierIdentityDocumentScanStatus.Pending, fixture.Document.ScanStatus);
    }

    private sealed class CoordinatorFixture
    {
        internal readonly byte[] Content = SyntheticPng();
        internal readonly SupplierIdentityDocument Document;
        internal readonly SupplierIdentityDocumentScanJobLease Lease = new(
            ScanJobId: 8,
            SupplierIdentityDocumentId: 42,
            AttemptCount: 1,
            LeaseId: Guid.NewGuid(),
            LeaseExpiresAtUtc: NowUtc.AddMinutes(2),
            RowVersion: [1, 2, 3, 4, 5, 6, 7, 8]);
        internal readonly FakeScanJobRepository Repository;
        internal readonly FakeDocumentRepository Documents;
        internal readonly FakePromotionStorage Storage = new();
        internal readonly FakeMalwareScanner Scanner = new();
        internal readonly SupplierIdentityDocumentScanCoordinator Coordinator;
        internal bool FailFinalizationAfterPromotion;

        internal CoordinatorFixture()
        {
            var hash = Convert.ToHexString(SHA256.HashData(Content)).ToLowerInvariant();
            Document = new SupplierIdentityDocument
            {
                SupplierId = 7,
                DocumentType = SupplierIdentityDocumentType.NicFront,
                StorageKey = new string('a', 64),
                DetectedContentType = "image/png",
                SizeBytes = Content.Length,
                UploadedAtUtc = NowUtc,
                ContentSha256 = hash
            };
            typeof(SupplierIdentityDocument).GetProperty(nameof(SupplierIdentityDocument.Id))!
                .SetValue(Document, 42);
            Storage.StagedContent = Content.ToArray();
            Repository = new FakeScanJobRepository(Document);
            Documents = new FakeDocumentRepository(Document);
            var validator = new FakeContentValidator();
            Coordinator = new SupplierIdentityDocumentScanCoordinator(
                Repository,
                Documents,
                Storage,
                validator,
                Scanner,
                new FixedTimeProvider(NowUtc));
            Repository.FinalizeHandler = async (callback, ct) =>
            {
                var decision = await callback(ct);
                if (FailFinalizationAfterPromotion)
                {
                    return SupplierIdentityDocumentScanFinalizationOutcome.PersistenceFailure;
                }

                if (FinalizationOverride is SupplierIdentityDocumentScanFinalizationOutcome overridden)
                {
                    return overridden;
                }

                return decision switch
                {
                    SupplierIdentityDocumentScanPromotionDecision.Verified => CompleteAtomically(),
                    SupplierIdentityDocumentScanPromotionDecision.IntegrityMismatch => FailAtomically(),
                    SupplierIdentityDocumentScanPromotionDecision.StorageAmbiguous =>
                        SupplierIdentityDocumentScanFinalizationOutcome.ManualReview,
                    _ => SupplierIdentityDocumentScanFinalizationOutcome.PromotionFailed
                };
            };
        }

        internal SupplierIdentityDocumentScanFinalizationOutcome? FinalizationOverride
        {
            get => Repository.FinalizationOverride;
            set => Repository.FinalizationOverride = value;
        }

        private SupplierIdentityDocumentScanFinalizationOutcome CompleteAtomically()
        {
            Document.ScanStatus = SupplierIdentityDocumentScanStatus.Passed;
            Repository.JobStatus = SupplierIdentityDocumentScanJobStatus.Completed;
            Repository.CompletedJobWrites++;
            return SupplierIdentityDocumentScanFinalizationOutcome.Completed;
        }

        private SupplierIdentityDocumentScanFinalizationOutcome FailAtomically()
        {
            Document.ScanStatus = SupplierIdentityDocumentScanStatus.Failed;
            Repository.JobStatus = SupplierIdentityDocumentScanJobStatus.ManualReview;
            return SupplierIdentityDocumentScanFinalizationOutcome.DocumentFailed;
        }
    }

    private sealed class FakeScanJobRepository(SupplierIdentityDocument document)
        : ISupplierIdentityDocumentScanJobRepository
    {
        internal bool OwnsLease { get; set; } = true;
        internal SupplierIdentityDocumentScanJobStatus JobStatus { get; set; } = SupplierIdentityDocumentScanJobStatus.Leased;
        internal int FinalizationCalls { get; private set; }
        internal int CompletedJobWrites { get; set; }
        internal string? LastFailureCode { get; private set; }
        internal bool LastFailureTransient { get; private set; }
        internal SupplierIdentityDocumentScanFinalizationOutcome? FinalizationOverride { get; set; }
        internal Func<Func<CancellationToken, Task<SupplierIdentityDocumentScanPromotionDecision>>,
            CancellationToken, Task<SupplierIdentityDocumentScanFinalizationOutcome>>? FinalizeHandler { get; set; }

        public Task AddRangeAsync(
            IEnumerable<SupplierIdentityDocumentScanJob> scanJobs,
            CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<int> ReconcileLegacyPendingDocumentsAsync(DateTime nowUtc, CancellationToken cancellationToken)
            => Task.FromResult(0);

        public Task<IReadOnlyList<int>> GetDueJobIdsAsync(DateTime nowUtc, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<int>>([]);

        public Task<SupplierIdentityDocumentScanJobClaimResult> TryClaimDueJobAsync(
            int scanJobId, DateTime nowUtc, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<SupplierIdentityDocumentScanJobRecoveryResult> RecoverExpiredLeasesAsync(
            DateTime nowUtc, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<SupplierIdentityDocumentScanJobMutationOutcome> CompleteAsync(
            int scanJobId, Guid leaseId, DateTime nowUtc, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<SupplierIdentityDocumentScanJobMutationOutcome> RecordFailureAsync(
            int scanJobId,
            Guid leaseId,
            DateTime nowUtc,
            SupplierIdentityDocumentScanJobFailureCode failureCode,
            bool transient,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!OwnsLease)
            {
                return Task.FromResult(SupplierIdentityDocumentScanJobMutationOutcome.LeaseNotOwned);
            }

            LastFailureCode = failureCode.ToString();
            LastFailureTransient = transient;
            JobStatus = transient
                ? SupplierIdentityDocumentScanJobStatus.RetryScheduled
                : SupplierIdentityDocumentScanJobStatus.ManualReview;
            return Task.FromResult(transient
                ? SupplierIdentityDocumentScanJobMutationOutcome.Updated
                : SupplierIdentityDocumentScanJobMutationOutcome.ManualReview);
        }

        public Task<bool> OwnsActiveLeaseAsync(
            int scanJobId,
            int supplierIdentityDocumentId,
            Guid leaseId,
            DateTime nowUtc,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(OwnsLease
                && scanJobId == 8
                && supplierIdentityDocumentId == 42
                && leaseId != Guid.Empty);
        }

        public async Task<SupplierIdentityDocumentScanFinalizationOutcome> FinalizeCleanScanAsync(
            int scanJobId,
            SupplierIdentityDocument expectedDocument,
            Guid leaseId,
            Func<CancellationToken, Task<SupplierIdentityDocumentScanPromotionDecision>> promoteAndVerifyFinalContent,
            CancellationToken cancellationToken)
        {
            FinalizationCalls++;
            if (!OwnsLease || FinalizationOverride == SupplierIdentityDocumentScanFinalizationOutcome.LeaseNotOwned)
            {
                return SupplierIdentityDocumentScanFinalizationOutcome.LeaseNotOwned;
            }

            if (FinalizeHandler is not null)
            {
                return await FinalizeHandler(promoteAndVerifyFinalContent, cancellationToken);
            }

            var decision = await promoteAndVerifyFinalContent(cancellationToken);
            return decision switch
            {
                SupplierIdentityDocumentScanPromotionDecision.Verified =>
                    SupplierIdentityDocumentScanFinalizationOutcome.Completed,
                SupplierIdentityDocumentScanPromotionDecision.IntegrityMismatch =>
                    SupplierIdentityDocumentScanFinalizationOutcome.DocumentFailed,
                SupplierIdentityDocumentScanPromotionDecision.StorageAmbiguous =>
                    SupplierIdentityDocumentScanFinalizationOutcome.ManualReview,
                _ => SupplierIdentityDocumentScanFinalizationOutcome.PromotionFailed
            };
        }

        public Task<SupplierIdentityDocumentScanFinalizationOutcome> FailDocumentAsync(
            int scanJobId,
            SupplierIdentityDocument expectedDocument,
            Guid leaseId,
            SupplierIdentityDocumentScanJobFailureCode failureCode,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!OwnsLease)
            {
                return Task.FromResult(SupplierIdentityDocumentScanFinalizationOutcome.LeaseNotOwned);
            }

            document.ScanStatus = SupplierIdentityDocumentScanStatus.Failed;
            JobStatus = SupplierIdentityDocumentScanJobStatus.ManualReview;
            LastFailureCode = failureCode.ToString();
            return Task.FromResult(SupplierIdentityDocumentScanFinalizationOutcome.DocumentFailed);
        }
    }

    private sealed class FakeDocumentRepository(SupplierIdentityDocument document) : ISupplierIdentityDocumentRepository
    {
        public Task<SupplierIdentityDocument?> GetByIdAsync(int documentId, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult<SupplierIdentityDocument?>(document);
        }

        public Task<SupplierIdentityDocument?> GetBySupplierAndTypeAsync(
            int supplierId, SupplierIdentityDocumentType documentType, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult<SupplierIdentityDocument?>(document.SupplierId == supplierId
                && document.DocumentType == documentType ? document : null);
        }

        public Task<IReadOnlyList<SupplierIdentityDocument>> GetBySupplierIdAsync(int supplierId, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<SupplierIdentityDocument>> GetTrackedBySupplierIdAsync(int supplierId, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task AddRangeAsync(IEnumerable<SupplierIdentityDocument> documents, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public void RemoveRange(IEnumerable<SupplierIdentityDocument> documents) => throw new NotSupportedException();
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakePromotionStorage : ISupplierIdentityDocumentStorage
    {
        internal byte[]? StagedContent { get; set; }
        internal byte[]? FinalContent { get; set; }
        internal byte[]? ContentToWriteOnPromotion { get; set; }
        internal bool HasPartial { get; set; }
        internal bool FailPromotion { get; set; }
        internal int OpenCalls { get; private set; }
        internal int PromoteCalls { get; private set; }

        public Task<SupplierIdentityDocumentStorageState> InspectAsync(string storageKey, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<SupplierIdentityDocumentPromotionState> InspectPromotionStateAsync(
            string storageKey,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var state = SupplierIdentityDocumentPromotionState.None;
            if (StagedContent is not null) state |= SupplierIdentityDocumentPromotionState.Staged;
            if (FinalContent is not null) state |= SupplierIdentityDocumentPromotionState.Final;
            if (HasPartial) state |= SupplierIdentityDocumentPromotionState.Partial;
            return Task.FromResult(state);
        }

        public string GenerateStorageKey() => throw new NotSupportedException();
        public Task<string> StageAsync(Stream source, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task StageAsync(string reservedStorageKey, Stream source, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Stream> OpenStagedReadAsync(string storageKey, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            OpenCalls++;
            return Task.FromResult<Stream>(StagedContent is null
                ? throw new FileNotFoundException()
                : new MemoryStream(StagedContent.ToArray(), writable: false));
        }

        public Task PromoteAsync(string storageKey, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            PromoteCalls++;
            if (FailPromotion)
            {
                throw new IOException("Synthetic promotion failure.");
            }

            if (FinalContent is not null)
            {
                throw new IOException("Refusing to overwrite synthetic final content.");
            }

            if (StagedContent is null)
            {
                throw new FileNotFoundException();
            }

            FinalContent = (ContentToWriteOnPromotion ?? StagedContent).ToArray();
            StagedContent = null;
            return Task.CompletedTask;
        }

        public Task<Stream> OpenReadAsync(string storageKey, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            OpenCalls++;
            return Task.FromResult<Stream>(FinalContent is null
                ? throw new FileNotFoundException()
                : new MemoryStream(FinalContent.ToArray(), writable: false));
        }

        public Task DeleteStagedAsync(string storageKey, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task DeleteAsync(string storageKey, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeContentValidator : ISupplierIdentityDocumentContentValidator
    {
        public Task<SupplierIdentityDocumentContentValidationResult> ValidateAsync(
            string storageKey, string originalExtension, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<SupplierIdentityDocumentContentValidationResult> ValidateStagedContentAsync(
            string storageKey, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public async Task<SupplierIdentityDocumentContentValidationResult> ValidateStreamAsync(
            Stream source,
            string originalExtension,
            CancellationToken cancellationToken)
        {
            using var content = new MemoryStream();
            await source.CopyToAsync(content, cancellationToken);
            var bytes = content.ToArray();
            var isPng = bytes.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
            var isJpeg = bytes.AsSpan().StartsWith(new byte[] { 0xff, 0xd8, 0xff });
            var detected = isPng ? "image/png" : isJpeg ? "image/jpeg" : null;
            var extensionMatches = detected == "image/png"
                ? originalExtension == ".png"
                : detected == "image/jpeg" && originalExtension == ".jpg";
            return new SupplierIdentityDocumentContentValidationResult
            {
                Outcome = detected is not null && extensionMatches
                    ? SupplierIdentityDocumentContentValidationOutcome.ValidDocument
                    : SupplierIdentityDocumentContentValidationOutcome.InvalidDocumentContent,
                ActualByteCount = bytes.Length,
                ContentSha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),
                DetectedContentType = detected
            };
        }
    }

    private sealed class FakeMalwareScanner : ISupplierDocumentMalwareScanner
    {
        internal int Calls { get; private set; }
        internal byte[]? ScannedContent { get; private set; }
        internal SupplierDocumentMalwareScanResult Result { get; set; } = SupplierDocumentMalwareScanResult.Clean();
        internal Func<Stream, CancellationToken, Task<SupplierDocumentMalwareScanResult>>? Handler { get; set; }

        public async Task<SupplierDocumentMalwareScanResult> ScanAsync(Stream documentContent, CancellationToken cancellationToken)
        {
            Calls++;
            if (Handler is not null)
            {
                return await Handler(documentContent, cancellationToken);
            }

            using var scanned = new MemoryStream();
            await documentContent.CopyToAsync(scanned, cancellationToken);
            ScannedContent = scanned.ToArray();
            return Result;
        }
    }

    private sealed class FixedTimeProvider(DateTime utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(utcNow);
    }

    private static byte[] SyntheticPng() => [137, 80, 78, 71, 13, 10, 26, 10, 1, 2, 3, 4];
    private static byte[] SyntheticJpeg() => [0xff, 0xd8, 0xff, 1, 2, 3, 4];
}
