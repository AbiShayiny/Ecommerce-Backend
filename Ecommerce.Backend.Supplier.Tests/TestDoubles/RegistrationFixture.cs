using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Services.Implementations.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Ecommerce_Backend.Application.Validators.Supplier;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Microsoft.AspNetCore.Http;

namespace Ecommerce.Backend.Supplier.Tests.TestDoubles;

internal sealed class RegistrationFixture
{
    internal readonly List<string> Events = new();
    internal readonly FakeRegistrationPersistence Persistence;
    internal readonly FakeRegistrationDocuments Documents;
    internal readonly FakeOperationLock Lock;
    internal readonly SupplierRegistrationService Service;
    internal RegistrationFixture()
    {
        Persistence = new(Events);
        Documents = new(Events);
        Lock = new(Events);
        Service = new(new RegisterSupplierRequestValidator(), Persistence, Documents, Documents, Documents, Lock);
    }
    internal static RegisterSupplierRequest Request(string business = " Business ", string password = "a sufficiently long password") => new()
    {
        BusinessName = business, BusinessRegistrationNumber = "BR-1", ContactNumber = "business phone",
        District = "district", BusinessType = "type", BusinessOfficialMail = "business@example.com",
        BusinessAddress = "address", CityOrTown = "city", BusinessDescription = "Description",
        FullName = " Owner ", Email = "owner@example.com", ResidentialAddress = "residential",
        NICNumber = "nic", MobileNumber = "mobile", Password = password, ConfirmPassword = password,
        NicFrontDocument = File("front.png"), NicBackDocument = File("back.png"), CategoryIds = new[] { 2, 3, 2 }
    };
    private static IFormFile File(string name) => new FormFile(new MemoryStream(new byte[] { 1, 2, 3 }), 0, 3, name, name);
}

internal sealed class FakeRegistrationPersistence(List<string> events) : ISupplierRegistrationPersistence
{
    internal bool Eligible = true;
    internal Exception? ReserveFailure;
    internal Exception? FinalFailure;
    internal SupplierRegistrationOutcome FinalOutcome = SupplierRegistrationOutcome.Succeeded;
    internal SupplierRegistrationOperation? Operation;
    internal IReadOnlyList<SupplierRegistrationOperationDocument>? Reservations;
    internal IReadOnlyCollection<int>? Categories;
    internal CancellationToken Token;
    internal int Finalizations;
    internal Action<SupplierRegistrationOperationLockToken>? BeforeFinalize;
    public Task<bool> CategoriesEligibleAsync(IReadOnlyCollection<int> ids, CancellationToken ct)
    { events.Add("categories"); Categories = ids; return Task.FromResult(Eligible); }
    public Task ReserveAsync(SupplierRegistrationOperation operation,
        IReadOnlyList<SupplierRegistrationOperationDocument> documents, CancellationToken ct)
    {
        events.Add("reserve"); Token = ct; Operation = operation; Reservations = documents;
        if (ReserveFailure is not null) throw ReserveFailure;
        return Task.CompletedTask;
    }
    public Task<SupplierRegistrationResult> FinalizeAsync(RegisterSupplierRequest request,
        SupplierRegistrationOperationLockToken token, CancellationToken ct)
    {
        events.Add("finalize"); Finalizations++; Token = ct;
        BeforeFinalize?.Invoke(token);
        if (Operation!.Id != token.OperationId) throw new InvalidOperationException();
        if (FinalFailure is not null) throw FinalFailure;
        return Task.FromResult(new SupplierRegistrationResult(FinalOutcome));
    }
}

internal sealed class FakeRegistrationDocuments(List<string> events) : ISupplierIdentityDocumentStorage,
    ISupplierRegistrationDocumentUploadService, ISupplierRegistrationDocumentCompletionService
{
    internal readonly Queue<SupplierRegistrationDocumentUploadOutcome> UploadResults = new();
    internal SupplierRegistrationDocumentCompletionOutcome Verification = SupplierRegistrationDocumentCompletionOutcome.AlreadyCompletedVerified;
    internal Exception? UploadFailure;
    internal int Uploads;
    internal int Verifications;
    internal CancellationToken Token;
    public string GenerateStorageKey() => Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
    public Task<SupplierRegistrationDocumentUploadResult> UploadAsync(Guid id, SupplierIdentityDocumentType type,
        string extension, Stream source, CancellationToken ct)
    {
        events.Add("upload-" + type); Uploads++; Token = ct;
        if (UploadFailure is not null) throw UploadFailure;
        return Task.FromResult(new SupplierRegistrationDocumentUploadResult
        { Outcome = UploadResults.Count == 0 ? SupplierRegistrationDocumentUploadOutcome.Completed : UploadResults.Dequeue() });
    }
    public Task<SupplierRegistrationDocumentCompletionResult> CompleteUnderLockAsync(SupplierRegistrationOperationLockToken token,
        SupplierIdentityDocumentType type, string extension, CancellationToken ct)
    {
        events.Add("verify-" + type); Verifications++;
        return Task.FromResult(new SupplierRegistrationDocumentCompletionResult { Outcome = Verification });
    }
    public Task<SupplierRegistrationDocumentCompletionResult> CompleteAsync(Guid id, SupplierIdentityDocumentType type,
        string extension, CancellationToken ct) => throw new NotSupportedException("Borrowed completion expected.");
    // Any new orchestration attempt to promote/delete or bypass uploads fails the test.
    public Task<SupplierIdentityDocumentStorageState> InspectAsync(string key, CancellationToken ct) => throw new NotSupportedException();
    public Task<SupplierIdentityDocumentPromotionState> InspectPromotionStateAsync(string key, CancellationToken ct) => throw new NotSupportedException();
    public Task StageAsync(string key, Stream source, CancellationToken ct) => throw new NotSupportedException();
    public Task<string> StageAsync(Stream source, CancellationToken ct) => throw new NotSupportedException();
    public Task<Stream> OpenStagedReadAsync(string key, CancellationToken ct) => throw new NotSupportedException();
    public Task<Stream> OpenReadAsync(string key, CancellationToken ct) => throw new NotSupportedException();
    public Task PromoteAsync(string key, CancellationToken ct) => throw new NotSupportedException();
    public Task DeleteStagedAsync(string key, CancellationToken ct) => throw new NotSupportedException();
    public Task DeleteAsync(string key, CancellationToken ct) => throw new NotSupportedException();
}
