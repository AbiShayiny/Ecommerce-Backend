using System.Reflection;
using System.Runtime.InteropServices;
using Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Ecommerce_Backend.Application.Services.Implementations.Supplier;
using Ecommerce_Backend.Domain.Entities.Supplier;

namespace Ecommerce.Backend.Supplier.Tests.TestDoubles;

internal sealed class WorkflowFixture
{
    internal readonly List<string> Events = new();
    internal readonly FakeRepository Repository = new();
    internal readonly FakeValidator Validator = new();
    internal readonly FakeStorage Storage = new();
    internal readonly FakeServiceScopeFactory Factory = new();
    internal readonly FakeServiceScope CompletionScope;
    internal readonly FakeServiceScope UploadScope;
    internal readonly FakeOperationLock Lock;
    internal readonly SupplierRegistrationDocumentCompletionService Completion;
    internal readonly SupplierRegistrationDocumentUploadService Upload;
    internal readonly TrackingInputStream Input = new();

    internal WorkflowFixture(bool upload = false)
    {
        Lock = new(Events);
        Completion = new(Factory, Lock);
        Upload = new(Factory, Lock);
        CompletionScope = new("completion-scope", Events);
        UploadScope = new("upload-scope", Events);
        foreach (var scope in new[] { CompletionScope, UploadScope })
        {
            scope.Services[typeof(ISupplierRegistrationOperationRepository)] = Repository;
            scope.Services[typeof(ISupplierIdentityDocumentContentValidator)] = Validator;
        }
        UploadScope.Services[typeof(ISupplierIdentityDocumentStorage)] = Storage;
        UploadScope.Services[typeof(ISupplierRegistrationDocumentCompletionService)] = Completion;
        if (upload) Factory.Scopes.Enqueue(UploadScope);
        Factory.Scopes.Enqueue(CompletionScope);
    }

    internal Task Complete(CancellationToken ct = default) => Completion.CompleteAsync(
        Repository.Operation.Id, SupplierIdentityDocumentType.NicFront, ".png", ct);
    internal Task UploadDocument(CancellationToken ct = default) => Upload.UploadAsync(
        Repository.Operation.Id, SupplierIdentityDocumentType.NicFront, ".png", Input, ct);

    // Observation only: never replace, reset or dispose the process-wide production gate.
    internal static int AdmissionCount => ((SemaphoreSlim)typeof(SupplierRegistrationDocumentUploadService)
        .GetField("UploadAdmission", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!).CurrentCount;
}

internal sealed class TrackingInputStream : MemoryStream
{
    internal byte[]? CapturedBuffer;
    internal int Disposals;
    internal TrackingInputStream() : base(new byte[] { 1, 2, 3 }, writable: false) { }
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        if (MemoryMarshal.TryGetArray((ReadOnlyMemory<byte>)buffer, out var segment)) CapturedBuffer = segment.Array;
        return base.ReadAsync(buffer, ct);
    }
    protected override void Dispose(bool disposing) { if (disposing) Disposals++; base.Dispose(disposing); }
}
