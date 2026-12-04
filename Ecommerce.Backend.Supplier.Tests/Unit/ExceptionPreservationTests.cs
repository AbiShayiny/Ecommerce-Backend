using Ecommerce_Backend.Application.Services.Implementations.Supplier;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class ExceptionPreservationTests
{
    internal const string Key = "SupplierDocument.CleanupFailures";

    [Fact]
    public async Task CleanupContinuesAfterSynchronousAndAsynchronousFailures()
    {
        var primary = new InvalidOperationException();
        var first = new IOException("scope");
        var second = new IOException("lease");
        var events = new List<int>();
        await SupplierDocumentExceptionPreservation.CleanupAsync(primary,
            () => { events.Add(1); throw first; },
            () => { events.Add(2); return ValueTask.CompletedTask; },
            () => { events.Add(3); return ValueTask.CompletedTask; },
            () => { events.Add(4); return new ValueTask(Task.FromException(second)); });
        Assert.Equal(new[] { 1, 2, 3, 4 }, events);
        Assert.Equal(new Exception[] { first, second }, Assert.IsType<List<Exception>>(primary.Data[Key]));
    }

    [Fact]
    public async Task NestedCleanupAppendsExistingDiagnostics()
    {
        var primary = new InvalidOperationException();
        var first = new IOException("inner");
        var second = new IOException("outer");
        primary.Data[Key] = new List<Exception> { first };
        await SupplierDocumentExceptionPreservation.CleanupAsync(primary, () => throw second);
        Assert.Equal(new Exception[] { first, second }, Assert.IsType<List<Exception>>(primary.Data[Key]));
    }

    [Fact]
    public async Task UnexpectedDiagnosticStringIsPreservedWithFallbackFailures()
    {
        var primary = new InvalidOperationException();
        var cleanup = new IOException();
        primary.Data[Key] = "pre-existing diagnostic";
        await SupplierDocumentExceptionPreservation.CleanupAsync(primary, () => throw cleanup);
        Assert.Equal("pre-existing diagnostic", primary.Data[Key]);
        Assert.Same(cleanup, Assert.Single(Assert.IsType<List<Exception>>(primary.Data[Key + ".Fallback.1"])));
    }

    [Fact]
    public async Task AbsentKeyCreatesOrderedCleanupCollection()
    {
        var primary = new InvalidOperationException();
        var first = new IOException("first");
        var second = new IOException("second");
        await SupplierDocumentExceptionPreservation.CleanupAsync(primary, () => throw first, () => throw second);
        Assert.Equal(new Exception[] { first, second }, Assert.IsType<List<Exception>>(primary.Data[Key]));
        Assert.Single(primary.Data.Keys.Cast<object>());
    }

    [Fact]
    public async Task ExistingCollectionIsNotReplaced()
    {
        var primary = new InvalidOperationException();
        var first = new IOException("existing");
        var second = new IOException("new");
        var collection = new List<Exception> { first };
        primary.Data[Key] = collection;
        await SupplierDocumentExceptionPreservation.CleanupAsync(primary, () => throw second);
        Assert.Same(collection, primary.Data[Key]);
        Assert.Equal(new Exception[] { first, second }, collection);
    }

    [Fact]
    public async Task UnexpectedObjectAndUnrelatedDiagnosticsRemainUnchanged()
    {
        var primary = new InvalidOperationException();
        var original = new object();
        var unrelated = new object();
        var cleanup = new IOException();
        primary.Data[Key] = original;
        primary.Data["Other.Component"] = unrelated;
        await SupplierDocumentExceptionPreservation.CleanupAsync(primary, () => throw cleanup);
        Assert.Same(original, primary.Data[Key]);
        Assert.Same(unrelated, primary.Data["Other.Component"]);
        Assert.Same(cleanup, Assert.Single(Assert.IsType<List<Exception>>(primary.Data[Key + ".Fallback.1"])));
    }

    [Fact]
    public async Task OccupiedNullIsPreservedRatherThanTreatedAsAbsent()
    {
        var primary = new InvalidOperationException();
        primary.Data[Key] = null;
        var cleanup = new IOException();
        await SupplierDocumentExceptionPreservation.CleanupAsync(primary, () => throw cleanup);
        Assert.True(primary.Data.Contains(Key));
        Assert.Null(primary.Data[Key]);
        Assert.Same(cleanup, Assert.Single(Assert.IsType<List<Exception>>(primary.Data[Key + ".Fallback.1"])));
    }

    [Fact]
    public async Task ExistingFallbackIsReusedEvenWithEarlierGap()
    {
        var primary = new InvalidOperationException();
        primary.Data[Key] = "reserved";
        var first = new IOException("existing");
        var second = new IOException("new");
        var collection = new List<Exception> { first };
        primary.Data[Key + ".Fallback.3"] = collection;
        await SupplierDocumentExceptionPreservation.CleanupAsync(primary, () => throw second);
        Assert.Same(collection, primary.Data[Key + ".Fallback.3"]);
        Assert.Equal(new Exception[] { first, second }, collection);
        Assert.False(primary.Data.Contains(Key + ".Fallback.1"));
    }

    [Fact]
    public async Task MultipleCollisionsPreserveEveryOccupiedValueAndNestedCallsReuseFallback()
    {
        var primary = new InvalidOperationException();
        var occupied = new object();
        primary.Data[Key] = "original";
        primary.Data[Key + ".Fallback.1"] = occupied;
        primary.Data[Key + ".Fallback.2"] = null;
        var first = new IOException("inner");
        var second = new IOException("outer");
        await SupplierDocumentExceptionPreservation.CleanupAsync(primary, () => throw first);
        var collection = Assert.IsType<List<Exception>>(primary.Data[Key + ".Fallback.3"]);
        await SupplierDocumentExceptionPreservation.CleanupAsync(primary, () => throw second);
        Assert.Equal("original", primary.Data[Key]);
        Assert.Same(occupied, primary.Data[Key + ".Fallback.1"]);
        Assert.True(primary.Data.Contains(Key + ".Fallback.2"));
        Assert.Null(primary.Data[Key + ".Fallback.2"]);
        Assert.Same(collection, primary.Data[Key + ".Fallback.3"]);
        Assert.Equal(new Exception[] { first, second }, collection);
        Assert.Equal(4, primary.Data.Count);
    }

    [Fact]
    public async Task LowestCompatibleFallbackWinsRegardlessOfDictionaryInsertionOrder()
    {
        var primary = new InvalidOperationException();
        primary.Data[Key] = "original";
        var later = new List<Exception>();
        var earlier = new List<Exception>();
        primary.Data[Key + ".Fallback.8"] = later;
        primary.Data[Key + ".Fallback.2"] = earlier;
        var cleanup = new IOException();
        await SupplierDocumentExceptionPreservation.CleanupAsync(primary, () => throw cleanup);
        Assert.Same(cleanup, Assert.Single(earlier));
        Assert.Empty(later);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RepeatedReferencesAreNotDuplicatedAcrossNestedCalls(bool fallback)
    {
        var primary = new InvalidOperationException();
        if (fallback) primary.Data[Key] = new object();
        var first = new IOException("first");
        var second = new IOException("second");
        await SupplierDocumentExceptionPreservation.CleanupAsync(primary, () => throw first, () => throw first);
        await SupplierDocumentExceptionPreservation.CleanupAsync(primary, () => throw second, () => throw first, () => throw second);
        var key = fallback ? Key + ".Fallback.1" : Key;
        Assert.Equal(new Exception[] { first, second }, Assert.IsType<List<Exception>>(primary.Data[key]));
    }

    [Fact]
    public async Task CleanupOnlyFailureRetainsOriginalInstanceStackAndFallbackDiagnostics()
    {
        var first = new IOException("scope");
        var second = new IOException("lease");
        var original = new object();
        first.Data[Key] = original;
        var actual = await Assert.ThrowsAsync<IOException>(async () =>
            await SupplierDocumentExceptionPreservation.CleanupAsync(null,
                () => ThrowCleanupFailure(first), () => throw second, () => throw second));
        Assert.Same(first, actual);
        Assert.Contains(nameof(ThrowCleanupFailure), actual.StackTrace!);
        Assert.Same(original, actual.Data[Key]);
        Assert.Same(second, Assert.Single(Assert.IsType<List<Exception>>(actual.Data[Key + ".Fallback.1"])));
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static ValueTask ThrowCleanupFailure(Exception failure) => throw failure;

    [Fact]
    public async Task NestedCompletionAndUploadPreservePrimaryAndAppendFallbackFailures()
    {
        var fixture = new TestDoubles.WorkflowFixture(upload: true);
        var primary = new Microsoft.EntityFrameworkCore.DbUpdateException("save");
        var original = new object();
        primary.Data[Key] = original;
        var inner = new IOException("completion scope");
        var outer = new IOException("upload scope");
        var lease = new IOException("lease");
        fixture.Repository.SaveFailure = primary;
        fixture.CompletionScope.Failure = inner;
        fixture.UploadScope.Failure = outer;
        fixture.Lock.DisposalFailure = lease;
        var actual = await Assert.ThrowsAsync<Microsoft.EntityFrameworkCore.DbUpdateException>(() => fixture.UploadDocument());
        Assert.Same(primary, actual);
        Assert.Same(original, actual.Data[Key]);
        Assert.Contains(nameof(TestDoubles.FakeRepository.ThrowSaveFailure), actual.StackTrace!);
        Assert.Equal(new Exception[] { inner, outer, lease }, Assert.IsType<List<Exception>>(actual.Data[Key + ".Fallback.1"]));
        Assert.Equal(new[] { "completion-scope", "upload-scope", "lease" }, fixture.Events);
        Assert.Equal(1, fixture.Repository.Saves);
        Assert.Equal(1, fixture.CompletionScope.Disposals);
        Assert.Equal(1, fixture.UploadScope.Disposals);
        Assert.Equal(1, Assert.Single(fixture.Lock.Streams).Disposals);
    }
}
