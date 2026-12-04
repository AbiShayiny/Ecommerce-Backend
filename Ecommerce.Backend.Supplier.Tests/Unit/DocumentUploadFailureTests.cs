using Ecommerce.Backend.Supplier.Tests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class DocumentUploadFailureTests
{
    [Fact]
    public async Task AsyncScopeDisposalCompletesBeforeBufferAdmissionAndLeaseRelease()
    {
        var f = new WorkflowFixture(upload: true);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.UploadScope.BeforeDisposeAsync = () => { entered.SetResult(); return release.Task; };
        var work = f.UploadDocument();
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.False(work.IsCompleted);
            Assert.Contains((byte)1, f.Input.CapturedBuffer!);
            Assert.Equal(1, WorkflowFixture.AdmissionCount);
            Assert.Equal(0, Assert.Single(f.Lock.Streams).Disposals);
        }
        finally { release.TrySetResult(); await work; }
        Assert.All(f.Input.CapturedBuffer!, b => Assert.Equal((byte)0, b));
        Assert.Equal(2, WorkflowFixture.AdmissionCount);
        Assert.Equal(1, Assert.Single(f.Lock.Streams).Disposals);
    }

    [Fact]
    public async Task LockContentionReleasesAdmissionWithoutDisposingUnacquiredResources()
    {
        var f = new WorkflowFixture(upload: true);
        f.Lock.Busy = true;
        var result = await f.Upload.UploadAsync(f.Repository.Operation.Id, f.Repository.Document.DocumentType, ".png", f.Input, default);
        Assert.Equal(Ecommerce_Backend.Application.DTOs.Supplier.SupplierRegistrationDocumentUploadOutcome.Busy, result.Outcome);
        Assert.Empty(f.Lock.Streams);
        Assert.Equal(0, f.Factory.Creations);
        Assert.Null(f.Input.CapturedBuffer);
        Assert.Equal(2, WorkflowFixture.AdmissionCount);
    }

    [Fact]
    public async Task NestedFailuresAccumulateAndCleanupOrderIsPreserved()
    {
        var f = new WorkflowFixture(upload: true);
        var primary = new DbUpdateException("save");
        var inner = new IOException("completion scope");
        var outer = new IOException("upload scope");
        var lease = new IOException("lease");
        f.Repository.SaveFailure = primary;
        f.CompletionScope.Failure = inner;
        f.UploadScope.Failure = outer;
        f.Lock.DisposalFailure = lease;
        f.UploadScope.BeforeDispose = () =>
        {
            Assert.Contains((byte)1, f.Input.CapturedBuffer!);
            Assert.Equal(1, WorkflowFixture.AdmissionCount);
        };
        f.Lock.BeforeDispose = () =>
        {
            Assert.All(f.Input.CapturedBuffer!, b => Assert.Equal((byte)0, b));
            Assert.Equal(2, WorkflowFixture.AdmissionCount);
            f.Events.Add("buffer-cleared/admission-restored");
        };
        var actual = await Assert.ThrowsAsync<DbUpdateException>(() => f.UploadDocument());
        Assert.Same(primary, actual);
        Assert.Contains(nameof(FakeRepository.ThrowSaveFailure), actual.StackTrace!);
        Assert.Equal(new Exception[] { inner, outer, lease }, Assert.IsType<List<Exception>>(actual.Data[ExceptionPreservationTests.Key]));
        Assert.Equal(new[] { "completion-scope", "upload-scope", "buffer-cleared/admission-restored", "lease" }, f.Events);
        Assert.Equal(1, f.Repository.Saves);
        Assert.Equal(1, f.CompletionScope.Disposals);
        Assert.Equal(1, f.UploadScope.Disposals);
        Assert.Equal(1, Assert.Single(f.Lock.Streams).Disposals);
        Assert.Equal(0, f.Input.Disposals);
    }

    [Fact]
    public async Task CancellationPreservesExactInstanceTokenAndAllReleases()
    {
        var f = new WorkflowFixture(upload: true);
        using var cancellation = new CancellationTokenSource();
        var primary = new OperationCanceledException(cancellation.Token);
        var cleanup = new IOException("scope");
        f.Repository.BeforeSave = _ => { cancellation.Cancel(); return Task.CompletedTask; };
        f.Repository.SaveFailure = primary;
        f.CompletionScope.Failure = cleanup;
        var actual = await Assert.ThrowsAsync<OperationCanceledException>(() => f.UploadDocument(cancellation.Token));
        Assert.Same(primary, actual);
        Assert.Equal(cancellation.Token, actual.CancellationToken);
        Assert.Contains(nameof(FakeRepository.ThrowSaveFailure), actual.StackTrace!);
        Assert.Same(cleanup, Assert.Single(Assert.IsType<List<Exception>>(actual.Data[ExceptionPreservationTests.Key])));
        Assert.Equal(1, f.Repository.Saves);
        Assert.Equal(1, f.CompletionScope.Disposals);
        Assert.Equal(1, f.UploadScope.Disposals);
        Assert.Equal(1, Assert.Single(f.Lock.Streams).Disposals);
        Assert.All(f.Input.CapturedBuffer!, b => Assert.Equal((byte)0, b));
        Assert.Equal(2, WorkflowFixture.AdmissionCount);
        Assert.Equal(0, f.Input.Disposals);
    }

    [Fact]
    public async Task SuccessClearsBufferAndReleasesOnlyOwnedResourcesOnce()
    {
        var f = new WorkflowFixture(upload: true);
        await f.UploadDocument();
        Assert.Equal(new[] { "completion-scope", "upload-scope", "lease" }, f.Events);
        Assert.Equal(1, f.CompletionScope.Disposals);
        Assert.Equal(1, f.UploadScope.Disposals);
        Assert.Equal(1, Assert.Single(f.Lock.Streams).Disposals);
        Assert.Equal(0, f.Input.Disposals);
        Assert.Equal(2, WorkflowFixture.AdmissionCount);
        Assert.All(f.Input.CapturedBuffer!, b => Assert.Equal((byte)0, b));
    }

    [Fact]
    public async Task InvalidRequestAcquiresNoScopeLeaseOrBuffer()
    {
        var f = new WorkflowFixture(upload: true);
        await f.Upload.UploadAsync(Guid.Empty, f.Repository.Document.DocumentType, ".png", f.Input, default);
        Assert.Equal(0, f.Factory.Creations);
        Assert.Empty(f.Lock.Streams);
        Assert.Null(f.Input.CapturedBuffer);
        Assert.Equal(0, f.Input.Disposals);
        Assert.Equal(2, WorkflowFixture.AdmissionCount);
    }
}
