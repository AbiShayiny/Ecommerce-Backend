using Ecommerce.Backend.Supplier.Tests.TestDoubles;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class DocumentCompletionFailureTests
{
    [Fact]
    public async Task DatabaseFailurePreservesInstanceAndThrowSite()
    {
        var f = new WorkflowFixture();
        var primary = new DbUpdateException("save");
        f.Repository.SaveFailure = primary;
        var actual = await Assert.ThrowsAsync<DbUpdateException>(() => f.Complete());
        Assert.Same(primary, actual);
        Assert.Contains(nameof(FakeRepository.ThrowSaveFailure), actual.StackTrace!);
        Assert.False(actual.Data.Contains(ExceptionPreservationTests.Key));
        Assert.Equal(new[] { "completion-scope", "lease" }, f.Events);
        Assert.Equal(1, f.Repository.Saves);
        Assert.Equal(1, f.CompletionScope.Disposals);
        Assert.Equal(1, Assert.Single(f.Lock.Streams).Disposals);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DatabaseFailureSurvivesScopeOrLeaseFailure(bool scopeFailure)
    {
        var f = new WorkflowFixture();
        var primary = new DbUpdateException("save");
        var secondary = new IOException("cleanup");
        f.Repository.SaveFailure = primary;
        if (scopeFailure) f.CompletionScope.Failure = secondary;
        else f.Lock.DisposalFailure = secondary;
        var actual = await Assert.ThrowsAsync<DbUpdateException>(() => f.Complete());
        Assert.Same(primary, actual);
        Assert.Contains(nameof(FakeRepository.ThrowSaveFailure), actual.StackTrace!);
        Assert.Same(secondary, Assert.Single(Assert.IsType<List<Exception>>(actual.Data[ExceptionPreservationTests.Key])));
        Assert.Equal(new[] { "completion-scope", "lease" }, f.Events);
        Assert.Equal(1, f.CompletionScope.Disposals);
        Assert.Equal(1, Assert.Single(f.Lock.Streams).Disposals);
        Assert.Equal(1, f.Repository.Saves);
    }

    [Fact]
    public async Task SuccessfulSaveWithMultipleDisposalFailuresThrowsFirstCleanupWithStack()
    {
        var f = new WorkflowFixture();
        var first = new IOException("scope");
        var second = new IOException("lease");
        f.CompletionScope.Failure = first;
        f.Lock.DisposalFailure = second;
        var actual = await Assert.ThrowsAsync<IOException>(() => f.Complete());
        Assert.Same(first, actual);
        Assert.Contains(nameof(FakeServiceScope.ThrowDisposalFailure), actual.StackTrace!);
        Assert.Same(second, Assert.Single(Assert.IsType<List<Exception>>(actual.Data[ExceptionPreservationTests.Key])));
        Assert.Equal(1, f.Repository.Saves);
        Assert.Equal(new[] { "completion-scope", "lease" }, f.Events);
    }

    [Fact]
    public async Task SuccessfulSaveWithSingleDisposalFailureThrowsItWithoutDiagnostics()
    {
        var f = new WorkflowFixture();
        var failure = new IOException("scope");
        f.CompletionScope.Failure = failure;
        var actual = await Assert.ThrowsAsync<IOException>(() => f.Complete());
        Assert.Same(failure, actual);
        Assert.Contains(nameof(FakeServiceScope.ThrowDisposalFailure), actual.StackTrace!);
        Assert.False(actual.Data.Contains(ExceptionPreservationTests.Key));
        Assert.Equal(1, Assert.Single(f.Lock.Streams).Disposals);
    }

    [Fact]
    public async Task ConcurrencyFailureRemainsExactTypeWithoutRetry()
    {
        var f = new WorkflowFixture();
        var primary = new DbUpdateConcurrencyException("conflict");
        var cleanup = new IOException();
        f.Repository.SaveFailure = primary;
        f.CompletionScope.Failure = cleanup;
        var actual = await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => f.Complete());
        Assert.Same(primary, actual);
        Assert.Contains(nameof(FakeRepository.ThrowSaveFailure), actual.StackTrace!);
        Assert.Same(cleanup, Assert.Single(Assert.IsType<List<Exception>>(actual.Data[ExceptionPreservationTests.Key])));
        Assert.Equal(1, f.Repository.Saves);
        Assert.Equal(1, f.CompletionScope.Disposals);
        Assert.Equal(1, Assert.Single(f.Lock.Streams).Disposals);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BorrowedLeaseRemainsCallerOwnedEvenOnFailure(bool fail)
    {
        var f = new WorkflowFixture();
        var lease = (await f.Lock.TryAcquireAsync(f.Repository.Operation.Id, default))!;
        try
        {
            if (fail) f.CompletionScope.Failure = new IOException();
            Task Act() => f.Completion.CompleteUnderLockAsync(lease.Token, SupplierIdentityDocumentType.NicFront, ".png", default);
            if (fail) await Assert.ThrowsAsync<IOException>(Act); else await Act();
            Assert.True(f.Lock.IsCurrentOwner(lease.Token));
            Assert.Equal(0, Assert.Single(f.Lock.Streams).Disposals);
            Assert.Equal(1, f.CompletionScope.Disposals);
        }
        finally { await lease.DisposeAsync(); }
        Assert.Equal(1, Assert.Single(f.Lock.Streams).Disposals);
    }
}
