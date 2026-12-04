using System.Security.Cryptography;
using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;
using Ecommerce_Backend.Application.Services.Implementations.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce.Backend.Supplier.Tests.TestDoubles;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class SupplierIdentityDocumentReviewServiceTests
{
    private static readonly Guid AdminId = Guid.NewGuid();

    [Fact]
    public async Task PassedDocumentReturnsVerifiedBytesAndAppendsAdminAudit()
    {
        var fixture = new ReviewFixture();

        var result = await fixture.Service.RetrieveAsync(
            fixture.SupplierId, SupplierIdentityDocumentType.NicFront, AdminId, default);

        Assert.Equal(SupplierIdentityDocumentReviewOutcome.Success, result.Outcome);
        Assert.Equal(fixture.Content, result.VerifiedContent);
        Assert.Equal("image/png", result.ContentType);
        Assert.Equal("supplier-nic-front.png", result.FileName);
        Assert.Equal(fixture.Content, fixture.Validator.ValidatedBytes);
        Assert.Equal(fixture.SupplierId, fixture.Audits.Last!.SupplierId);
        Assert.Equal(SupplierIdentityDocumentType.NicFront, fixture.Audits.Last.DocumentType);
        Assert.Equal(AdminId, fixture.Audits.Last.AccessedByAdminId);
        Assert.Equal(DateTimeKind.Utc, fixture.Audits.Last.AccessedAtUtc.Kind);
    }

    [Theory]
    [InlineData(SupplierIdentityDocumentScanStatus.Pending)]
    [InlineData(SupplierIdentityDocumentScanStatus.Failed)]
    public async Task NonPassedDocumentsAreNotServedOrAudited(SupplierIdentityDocumentScanStatus status)
    {
        var fixture = new ReviewFixture();
        fixture.Document.ScanStatus = status;

        var result = await fixture.Service.RetrieveAsync(
            fixture.SupplierId, SupplierIdentityDocumentType.NicFront, AdminId, default);

        Assert.Equal(SupplierIdentityDocumentReviewOutcome.NotPassed, result.Outcome);
        Assert.Null(result.VerifiedContent);
        Assert.Null(fixture.Audits.Last);
    }

    [Fact]
    public async Task MetadataMismatchDeniesDocumentAndDoesNotAudit()
    {
        var fixture = new ReviewFixture();
        fixture.Validator.Hash = new string('f', 64);

        var result = await fixture.Service.RetrieveAsync(
            fixture.SupplierId, SupplierIdentityDocumentType.NicFront, AdminId, default);

        Assert.Equal(SupplierIdentityDocumentReviewOutcome.Unsafe, result.Outcome);
        Assert.Null(result.VerifiedContent);
        Assert.Null(fixture.Audits.Last);
    }

    [Fact]
    public async Task StagedAndFinalStorageStateDeniesDocument()
    {
        var fixture = new ReviewFixture();
        fixture.Storage.State = SupplierIdentityDocumentPromotionState.Staged | SupplierIdentityDocumentPromotionState.Final;

        var result = await fixture.Service.RetrieveAsync(
            fixture.SupplierId, SupplierIdentityDocumentType.NicFront, AdminId, default);

        Assert.Equal(SupplierIdentityDocumentReviewOutcome.Unsafe, result.Outcome);
        Assert.Null(fixture.Audits.Last);
    }

    [Fact]
    public async Task AuditPersistenceFailureDeniesDocumentAndClearsContent()
    {
        var fixture = new ReviewFixture();
        fixture.Audits.Fail = true;

        var result = await fixture.Service.RetrieveAsync(
            fixture.SupplierId, SupplierIdentityDocumentType.NicFront, AdminId, default);

        Assert.Equal(SupplierIdentityDocumentReviewOutcome.AuditFailure, result.Outcome);
        Assert.Null(result.VerifiedContent);
    }

    private sealed class ReviewFixture
    {
        internal readonly int SupplierId = 27;
        internal readonly byte[] Content = [137, 80, 78, 71, 13, 10, 26, 10, 5, 6];
        internal readonly SupplierIdentityDocument Document;
        internal readonly TestStorage Storage;
        internal readonly TestValidator Validator;
        internal readonly TestAuditRepository Audits;
        internal readonly SupplierIdentityDocumentReviewService Service;

        internal ReviewFixture()
        {
            var hash = Convert.ToHexString(SHA256.HashData(Content)).ToLowerInvariant();
            Document = new SupplierIdentityDocument
            {
                SupplierId = SupplierId,
                DocumentType = SupplierIdentityDocumentType.NicFront,
                StorageKey = new string('a', 64),
                DetectedContentType = "image/png",
                SizeBytes = Content.Length,
                ContentSha256 = hash,
                UploadedAtUtc = DateTime.UtcNow,
                ScanStatus = SupplierIdentityDocumentScanStatus.Passed
            };
            Storage = new TestStorage(Content);
            Validator = new TestValidator(Content.Length, hash);
            Audits = new TestAuditRepository();
            var supplier = FakeSupplierRepository.CreateSupplier(
                SupplierId, SupplierApprovalStatus.Approved, "supplier@example.test");
            Service = new SupplierIdentityDocumentReviewService(
                new FakeSupplierRepository([supplier]),
                new TestDocumentRepository(Document),
                Audits,
                Storage,
                Validator,
                TimeProvider.System);
        }
    }

    private sealed class TestDocumentRepository(SupplierIdentityDocument document) : ISupplierIdentityDocumentRepository
    {
        public Task<SupplierIdentityDocument?> GetByIdAsync(int documentId, CancellationToken cancellationToken)
            => Task.FromResult<SupplierIdentityDocument?>(documentId == document.Id ? document : null);
        public Task<SupplierIdentityDocument?> GetBySupplierAndTypeAsync(
            int supplierId, SupplierIdentityDocumentType documentType, CancellationToken cancellationToken)
            => Task.FromResult<SupplierIdentityDocument?>(document.SupplierId == supplierId && document.DocumentType == documentType
                ? document : null);
        public Task<IReadOnlyList<SupplierIdentityDocument>> GetBySupplierIdAsync(int supplierId, CancellationToken cancellationToken)
            => throw new NotSupportedException();
        public Task<IReadOnlyList<SupplierIdentityDocument>> GetTrackedBySupplierIdAsync(int supplierId, CancellationToken cancellationToken)
            => throw new NotSupportedException();
        public Task AddRangeAsync(IEnumerable<SupplierIdentityDocument> documents, CancellationToken cancellationToken)
            => throw new NotSupportedException();
        public void RemoveRange(IEnumerable<SupplierIdentityDocument> documents) => throw new NotSupportedException();
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class TestStorage(byte[] content) : ISupplierIdentityDocumentStorage
    {
        internal SupplierIdentityDocumentPromotionState State { get; set; } = SupplierIdentityDocumentPromotionState.Final;
        public Task<SupplierIdentityDocumentPromotionState> InspectPromotionStateAsync(string storageKey, CancellationToken cancellationToken)
            => Task.FromResult(State);
        public Task<Stream> OpenReadAsync(string storageKey, CancellationToken cancellationToken)
            => Task.FromResult<Stream>(new MemoryStream(content.ToArray(), writable: false));
        public Task<SupplierIdentityDocumentStorageState> InspectAsync(string storageKey, CancellationToken cancellationToken) => throw new NotSupportedException();
        public string GenerateStorageKey() => throw new NotSupportedException();
        public Task<string> StageAsync(Stream source, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task StageAsync(string reservedStorageKey, Stream source, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<Stream> OpenStagedReadAsync(string storageKey, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task PromoteAsync(string storageKey, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task DeleteStagedAsync(string storageKey, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task DeleteAsync(string storageKey, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class TestValidator(int size, string hash) : ISupplierIdentityDocumentContentValidator
    {
        internal string Hash { get; set; } = hash;
        internal byte[]? ValidatedBytes { get; private set; }

        public async Task<SupplierIdentityDocumentContentValidationResult> ValidateStreamAsync(
            Stream source, string originalExtension, CancellationToken cancellationToken)
        {
            using var bytes = new MemoryStream();
            await source.CopyToAsync(bytes, cancellationToken);
            ValidatedBytes = bytes.ToArray();
            return new SupplierIdentityDocumentContentValidationResult
            {
                Outcome = SupplierIdentityDocumentContentValidationOutcome.ValidDocument,
                DetectedContentType = "image/png",
                ContentSha256 = Hash,
                ActualByteCount = size
            };
        }

        public Task<SupplierIdentityDocumentContentValidationResult> ValidateAsync(string storageKey, string originalExtension, CancellationToken cancellationToken)
            => throw new NotSupportedException();
        public Task<SupplierIdentityDocumentContentValidationResult> ValidateStagedContentAsync(string storageKey, CancellationToken cancellationToken)
            => throw new NotSupportedException();
    }

    private sealed class TestAuditRepository : ISupplierIdentityDocumentAccessAuditRepository
    {
        internal SupplierIdentityDocumentAccessAudit? Last { get; private set; }
        internal bool Fail { get; set; }

        public Task AppendAsync(SupplierIdentityDocumentAccessAudit audit, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Fail)
            {
                throw new InvalidOperationException("Synthetic persistence failure.");
            }

            Last = audit;
            return Task.CompletedTask;
        }
    }
}
