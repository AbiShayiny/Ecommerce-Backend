using Ecommerce.Backend.Supplier.Tests.TestDoubles;
using Ecommerce_Backend.Application.DTOs.Supplier;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class UploadAdmissionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TwoUploadsAdmittedThirdBusyAndCapacityRecovers(bool fail)
    {
        var first = new WorkflowFixture(upload: true);
        var second = new WorkflowFixture(upload: true);
        var enteredFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var enteredSecond = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        first.Repository.BeforeSave = _ => { enteredFirst.SetResult(); return release.Task; };
        second.Repository.BeforeSave = _ => { enteredSecond.SetResult(); return release.Task; };
        if (fail)
        {
            first.Repository.SaveFailure = new IOException("save");
            second.Repository.SaveFailure = new IOException("save");
        }
        var a = first.UploadDocument();
        var b = second.UploadDocument();
        try
        {
            await Task.WhenAll(enteredFirst.Task, enteredSecond.Task).WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(0, WorkflowFixture.AdmissionCount);
            Assert.All(first.Lock.Streams.Concat(second.Lock.Streams), s => Assert.Equal(0, s.Disposals));
            var third = new WorkflowFixture(upload: true);
            var busyTask = third.Upload.UploadAsync(third.Repository.Operation.Id, third.Repository.Document.DocumentType, ".png", third.Input, default);
            Assert.True(busyTask.IsCompletedSuccessfully);
            Assert.Equal(SupplierRegistrationDocumentUploadOutcome.Busy, (await busyTask).Outcome);
            Assert.Empty(third.Lock.Streams);
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => third.UploadDocument(cancelled.Token));
            Assert.Equal(0, third.Factory.Creations);
        }
        finally
        {
            release.TrySetResult();
            // Observe both tasks even if a preceding assertion fails, restoring the static gate.
            try { await Task.WhenAll(a, b); } catch when (fail) { }
        }
        if (fail)
        {
            Assert.IsType<IOException>(a.Exception!.InnerException);
            Assert.IsType<IOException>(b.Exception!.InnerException);
        }
        Assert.Equal(2, WorkflowFixture.AdmissionCount);
        Assert.Equal(1, Assert.Single(first.Lock.Streams).Disposals);
        Assert.Equal(1, Assert.Single(second.Lock.Streams).Disposals);
        await new WorkflowFixture(upload: true).UploadDocument();
        Assert.Equal(2, WorkflowFixture.AdmissionCount);
    }
}
