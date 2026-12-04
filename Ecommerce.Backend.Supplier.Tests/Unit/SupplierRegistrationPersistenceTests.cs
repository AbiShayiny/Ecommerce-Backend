using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Repositories.Implementations.Supplier;
using Ecommerce_Backend.Application.Services.Implementations.Supplier;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class SupplierRegistrationPersistenceTests
{
    [Fact]
    public void DocumentMetadataComesFromCompletedReservationsAndRemainsPending()
    {
        var documents = Pair(Guid.NewGuid());
        var metadata = SupplierRegistrationPersistence.MapDocuments(42, documents);
        Assert.Equal(2, metadata.Length);
        for (var index = 0; index < metadata.Length; index++)
        {
            Assert.Equal(42, metadata[index].SupplierId);
            Assert.Equal(documents[index].StorageKey, metadata[index].StorageKey);
            Assert.Equal(documents[index].DocumentType, metadata[index].DocumentType);
            Assert.Equal(documents[index].DetectedContentType, metadata[index].DetectedContentType);
            Assert.Equal(documents[index].ContentLengthBytes!.Value, metadata[index].SizeBytes);
            Assert.Equal(documents[index].ContentSha256, metadata[index].ContentSha256);
            Assert.Equal(documents[index].CompletedAtUtc!.Value, metadata[index].UploadedAtUtc);
            Assert.Equal(SupplierIdentityDocumentScanStatus.Pending, metadata[index].ScanStatus);
            Assert.Equal(0, metadata[index].Id);
        }
    }

    [Fact]
    public void EachCompletedNicDocumentGetsOneQueuedJobLinkedToItsIdentityDocument()
    {
        var nowUtc = new DateTime(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);
        var operationId = Guid.NewGuid();
        var identityDocuments = SupplierRegistrationPersistence.MapDocuments(42, Pair(operationId));
        var jobs = SupplierRegistrationPersistence.MapScanJobs(identityDocuments, nowUtc);

        Assert.Equal(2, jobs.Length);
        foreach (var job in jobs)
        {
            var linkedDocument = Assert.Single(identityDocuments,
                document => document.DocumentType == job.SupplierIdentityDocument!.DocumentType);
            Assert.Same(linkedDocument, job.SupplierIdentityDocument);
            Assert.Equal(linkedDocument.Id, job.SupplierIdentityDocumentId);
            Assert.Equal(nowUtc, job.NextAttemptAtUtc);
            Assert.Equal(SupplierIdentityDocumentScanJobStatus.Queued, job.Status);
            Assert.Null(job.LeaseId);
            Assert.Null(job.LeaseExpiresAtUtc);
            Assert.Equal(SupplierIdentityDocumentScanStatus.Pending, linkedDocument.ScanStatus);
        }
    }

    [Fact]
    public async Task ScanJobRepositoryTracksJobsWithGeneratedDocumentKeysWithoutSaving()
    {
        var identityDocuments = SupplierRegistrationPersistence.MapDocuments(42, Pair(Guid.NewGuid()));
        var jobs = SupplierRegistrationPersistence.MapScanJobs(
            identityDocuments,
            new DateTime(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc));
        using var db = CreateModelOnlyContext();
        db.Set<SupplierIdentityDocument>().AddRange(identityDocuments);
        var repository = new SupplierIdentityDocumentScanJobRepository(
            db,
            Options.Create(new Ecommerce_Backend.Infrastructure.ExternalServices.MalwareScanning.SupplierIdentityDocumentScanJobOptions()),
            TimeProvider.System);

        await repository.AddRangeAsync(jobs, CancellationToken.None);

        foreach (var job in jobs)
        {
            var document = job.SupplierIdentityDocument!;
            var temporaryDocumentId = db.Entry(document).Property(item => item.Id).CurrentValue;
            Assert.NotEqual(0, temporaryDocumentId);
            var documentIdForeignKey = db.Entry(job).Property(item => item.SupplierIdentityDocumentId);
            Assert.Equal(temporaryDocumentId, documentIdForeignKey.CurrentValue);
            Assert.True(documentIdForeignKey.IsTemporary);
            Assert.Equal(EntityState.Added, db.Entry(job).State);
            Assert.Equal(EntityState.Added, db.Entry(document).State);
        }
    }

    [Fact]
    public void AlreadyCommittedOrInvalidOperationCannotBeFinalizedAgain()
    {
        var operationId = Guid.NewGuid();
        var documents = Pair(operationId);
        var operation = new SupplierRegistrationOperation
        {
            Id = operationId,
            CreatedAtUtc = DateTime.UtcNow,
            LastActivityAtUtc = DateTime.UtcNow
        };

        Assert.True(SupplierRegistrationPersistence.CanFinalizeOperation(operation, operationId, documents));

        operation.Status = SupplierRegistrationOperationStatus.Committed;
        operation.SupplierId = 42;
        Assert.False(SupplierRegistrationPersistence.CanFinalizeOperation(operation, operationId, documents));

        operation.Status = SupplierRegistrationOperationStatus.InProgress;
        operation.SupplierId = null;
        documents[1].ContentSha256 = null;
        Assert.False(SupplierRegistrationPersistence.CanFinalizeOperation(operation, operationId, documents));
    }

    [Fact]
    public async Task ScanJobFinalizationFailureInvokesRegistrationTransactionRollback()
    {
        var transaction = new RegistrationTransaction();
        var operationId = Guid.NewGuid();
        var identityDocuments = SupplierRegistrationPersistence.MapDocuments(42, Pair(operationId));
        var jobs = SupplierRegistrationPersistence.MapScanJobs(
            identityDocuments,
            new DateTime(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc));
        using var db = CreateModelOnlyContext();
        db.Set<SupplierIdentityDocument>().AddRange(identityDocuments);
        var scanJobRepository = new SupplierIdentityDocumentScanJobRepository(
            db,
            Options.Create(new Ecommerce_Backend.Infrastructure.ExternalServices.MalwareScanning.SupplierIdentityDocumentScanJobOptions()),
            TimeProvider.System);

        await Assert.ThrowsAsync<DbUpdateException>(() => SupplierRegistrationPersistence.FinishTransactionAsync(
            transaction,
            operationId,
            async () =>
            {
                await scanJobRepository.AddRangeAsync(jobs, CancellationToken.None);
                Assert.Equal(2, db.ChangeTracker.Entries<SupplierIdentityDocumentScanJob>().Count());
                throw new DbUpdateException("synthetic registration failure");
            },
            CancellationToken.None));

        Assert.Equal(new[] { "rollback", "dispose" }, transaction.Events);
    }

    [Fact]
    public async Task SuccessfulWorkCommitsOnceThenDisposes()
    {
        var tx = new RegistrationTransaction(); using var cancellation = new CancellationTokenSource();
        var result = await SupplierRegistrationPersistence.FinishTransactionAsync(tx, Guid.NewGuid(),
            () => Task.FromResult(new SupplierRegistrationResult(SupplierRegistrationOutcome.Succeeded)), cancellation.Token);
        Assert.Equal(SupplierRegistrationOutcome.Succeeded, result.Outcome);
        Assert.Equal(new[] { "commit", "dispose" }, tx.Events);
        Assert.Equal(cancellation.Token, tx.CommitToken);
    }

    [Theory]
    [InlineData(SupplierRegistrationOutcome.InvalidRequest)]
    [InlineData(SupplierRegistrationOutcome.InvalidCategories)]
    [InlineData(SupplierRegistrationOutcome.Conflict)]
    public async Task RejectedWorkRollsBackWithoutCommit(SupplierRegistrationOutcome outcome)
    {
        var tx = new RegistrationTransaction();
        Assert.Equal(outcome, (await SupplierRegistrationPersistence.FinishTransactionAsync(tx, Guid.NewGuid(),
            () => Task.FromResult(new SupplierRegistrationResult(outcome)), default)).Outcome);
        Assert.Equal(new[] { "rollback", "dispose" }, tx.Events);
    }

    [Fact]
    public async Task WorkFailureSurvivesRollbackAndDisposalFailures()
    {
        var primary = new DbUpdateConcurrencyException();
        var rollback = new IOException("rollback"); var disposal = new IOException("dispose");
        var tx = new RegistrationTransaction { RollbackFailure = rollback, DisposeFailure = disposal };
        var actual = await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            SupplierRegistrationPersistence.FinishTransactionAsync(tx, Guid.NewGuid(), () => throw primary, default));
        Assert.Same(primary, actual);
        Assert.Equal(new Exception[] { rollback, disposal }, Assert.IsType<List<Exception>>(primary.Data["SupplierDocument.CleanupFailures"]));
        Assert.True(primary.Data.Contains(SupplierRegistrationPersistence.UncertainCommitKey));
        Assert.Equal(new[] { "rollback", "dispose" }, tx.Events);
    }

    [Fact]
    public async Task CommitFailureIsUncertainEvenWhenRollbackSucceeds()
    {
        var failure = new IOException("acknowledgement lost"); var id = Guid.NewGuid();
        var tx = new RegistrationTransaction { CommitFailure = failure };
        var actual = await Assert.ThrowsAsync<IOException>(() => SupplierRegistrationPersistence.FinishTransactionAsync(
            tx, id, () => Task.FromResult(new SupplierRegistrationResult(SupplierRegistrationOutcome.Succeeded)), default));
        Assert.Same(failure, actual);
        Assert.Equal(id, actual.Data[SupplierRegistrationPersistence.UncertainCommitKey]);
        Assert.Equal(new[] { "commit", "rollback", "dispose" }, tx.Events);
    }

    [Fact]
    public async Task CancellationBeforeCommitRollsBackWithNonCancelledCleanupToken()
    {
        var tx = new RegistrationTransaction(); using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SupplierRegistrationPersistence.FinishTransactionAsync(
            tx, Guid.NewGuid(), () => Task.FromResult(new SupplierRegistrationResult(SupplierRegistrationOutcome.Succeeded)), cancellation.Token));
        Assert.Equal(new[] { "rollback", "dispose" }, tx.Events);
        Assert.Equal(CancellationToken.None, tx.RollbackToken);
    }

    [Fact]
    public async Task CancellationDuringCommitIsUncertainAndKeepsOriginalException()
    {
        using var cancellation = new CancellationTokenSource();
        var failure = new OperationCanceledException(cancellation.Token);
        var tx = new RegistrationTransaction { CommitFailure = failure };
        Assert.Same(failure, await Assert.ThrowsAsync<OperationCanceledException>(() =>
            SupplierRegistrationPersistence.FinishTransactionAsync(tx, Guid.NewGuid(),
                () => Task.FromResult(new SupplierRegistrationResult(SupplierRegistrationOutcome.Succeeded)), cancellation.Token)));
        Assert.True(failure.Data.Contains(SupplierRegistrationPersistence.UncertainCommitKey));
    }

    [Fact]
    public async Task SuccessfulCommitDoesNotRollbackWhenDisposalFails()
    {
        var failure = new IOException("dispose"); var tx = new RegistrationTransaction { DisposeFailure = failure };
        Assert.Same(failure, await Assert.ThrowsAsync<IOException>(() => SupplierRegistrationPersistence.FinishTransactionAsync(
            tx, Guid.NewGuid(), () => Task.FromResult(new SupplierRegistrationResult(SupplierRegistrationOutcome.Succeeded)), default)));
        Assert.Equal(new[] { "commit", "dispose" }, tx.Events);
    }

    [Fact]
    public void IdentityStoreMustShareExactContextInstance()
    {
        // Constructing these contexts/stores does not open a connection or execute SQL.
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer("Server=localhost;Database=NotAccessed;Integrated Security=true").Options;
        using var first = new ApplicationDbContext(options);
        using var second = new ApplicationDbContext(options);
        using var shared = new UserStore<ApplicationUser, IdentityRole<Guid>, ApplicationDbContext, Guid>(first);
        using var different = new UserStore<ApplicationUser, IdentityRole<Guid>, ApplicationDbContext, Guid>(second);
        SupplierRegistrationPersistence.EnsureSharedIdentityStore(first, shared);
        Assert.Throws<InvalidOperationException>(() => SupplierRegistrationPersistence.EnsureSharedIdentityStore(first, different));
        using var roleless = new UserOnlyStore<ApplicationUser, ApplicationDbContext, Guid>(first);
        Assert.Throws<InvalidOperationException>(() => SupplierRegistrationPersistence.EnsureSharedIdentityStore(first, roleless));
    }

    [Fact]
    public void ProductionIdentityRegistrationResolvesSameContextStore()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<ApplicationDbContext>(options => options.UseSqlServer(
            "Server=localhost;Database=NotAccessed;Integrated Security=true"));
        services.AddIdentityCore<ApplicationUser>().AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<ApplicationDbContext>();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        SupplierRegistrationPersistence.EnsureSharedIdentityStore(
            scope.ServiceProvider.GetRequiredService<ApplicationDbContext>(),
            scope.ServiceProvider.GetRequiredService<IUserStore<ApplicationUser>>());
    }

    [Theory]
    [InlineData("none")]
    [InlineData("missing-back")]
    [InlineData("same-type")]
    [InlineData("foreign-operation")]
    [InlineData("same-key")]
    [InlineData("missing-hash")]
    [InlineData("invalid-mime")]
    [InlineData("non-utc")]
    [InlineData("oversize")]
    public void IncompleteOrInconsistentReceiptsCannotFinalize(string defect)
    {
        var id = Guid.NewGuid(); var documents = Pair(id);
        Assert.True(SupplierRegistrationPersistence.ValidCompletedPair(id, documents));
        switch (defect)
        {
            case "none": documents.Clear(); break;
            case "missing-back": documents.RemoveAt(1); break;
            case "same-type": documents[1].DocumentType = documents[0].DocumentType; break;
            case "foreign-operation": documents[1].OperationId = Guid.NewGuid(); break;
            case "same-key": documents[1].StorageKey = documents[0].StorageKey; break;
            case "missing-hash": documents[1].ContentSha256 = null; break;
            case "invalid-mime": documents[1].DetectedContentType = "application/pdf"; break;
            case "non-utc": documents[1].CompletedAtUtc = DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Unspecified); break;
            case "oversize": documents[1].ContentLengthBytes = 5_242_881; break;
        }
        Assert.False(SupplierRegistrationPersistence.ValidCompletedPair(id, documents));
    }

    private static List<SupplierRegistrationOperationDocument> Pair(Guid id) =>
        new[] { SupplierIdentityDocumentType.NicFront, SupplierIdentityDocumentType.NicBack }.Select(type =>
            new SupplierRegistrationOperationDocument
            {
                OperationId = id, DocumentType = type, StorageKey = new string((char)('a' + (int)type), 64),
                ContentLengthBytes = 3, ContentSha256 = new string('a', 64),
                DetectedContentType = "image/png", CompletedAtUtc = DateTime.UtcNow
            }).ToList();

    private static ApplicationDbContext CreateModelOnlyContext()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer("Server=localhost;Database=NotAccessed;Integrated Security=true")
            .Options;
        return new ApplicationDbContext(options);
    }
}

internal sealed class RegistrationTransaction : IDbContextTransaction
{
    internal readonly List<string> Events = new();
    internal Exception? CommitFailure;
    internal Exception? RollbackFailure;
    internal Exception? DisposeFailure;
    internal CancellationToken CommitToken;
    internal CancellationToken RollbackToken;
    public Guid TransactionId { get; } = Guid.NewGuid();
    public bool SupportsSavepoints => false;
    public Task CommitAsync(CancellationToken ct = default)
    {
        Events.Add("commit"); CommitToken = ct;
        return CommitFailure is null ? Task.CompletedTask : Task.FromException(CommitFailure);
    }
    public Task RollbackAsync(CancellationToken ct = default)
    {
        Events.Add("rollback"); RollbackToken = ct;
        return RollbackFailure is null ? Task.CompletedTask : Task.FromException(RollbackFailure);
    }
    public ValueTask DisposeAsync()
    {
        Events.Add("dispose");
        return DisposeFailure is null ? ValueTask.CompletedTask : new ValueTask(Task.FromException(DisposeFailure));
    }
    public void Dispose() => throw new NotSupportedException();
    public void Commit() => throw new NotSupportedException();
    public void Rollback() => throw new NotSupportedException();
    public void CreateSavepoint(string name) => throw new NotSupportedException();
    public Task CreateSavepointAsync(string name, CancellationToken ct = default) => throw new NotSupportedException();
    public void RollbackToSavepoint(string name) => throw new NotSupportedException();
    public Task RollbackToSavepointAsync(string name, CancellationToken ct = default) => throw new NotSupportedException();
    public void ReleaseSavepoint(string name) => throw new NotSupportedException();
    public Task ReleaseSavepointAsync(string name, CancellationToken ct = default) => throw new NotSupportedException();
}
