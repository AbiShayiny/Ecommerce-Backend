using System.Text.Json;
using System.Security.Claims;
using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;
using Ecommerce_Backend.Application.Services.Implementations.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Microsoft.EntityFrameworkCore;
using Xunit;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class SupplierProfileServiceTests
{
    [Fact]
    public async Task GetReturnsExplicitProfileProjectionForJwtSubject()
    {
        var userId = Guid.NewGuid();
        var supplier = CreateSupplier(userId, SupplierApprovalStatus.Approved);
        var unrelated = CreateSupplier(Guid.NewGuid(), SupplierApprovalStatus.Approved);
        var repository = new ProfileRepository([supplier, unrelated]);
        var service = CreateService(repository);

        var result = await service.GetOwnProfileAsync(Principal(userId), default);

        Assert.Equal(SupplierProfileOperationOutcome.Succeeded, result.Outcome);
        Assert.Equal(supplier.BusinessName, result.Profile!.BusinessName);
        Assert.Equal(supplier.OwnerContactName, result.Profile.OwnerContactName);
        Assert.Equal(supplier.Phone, result.Profile.Phone);
        Assert.Equal(supplier.RowVersion, result.RowVersion);
        Assert.DoesNotContain("OwnerNicNumber", result.Profile.GetType().GetProperties().Select(p => p.Name));
        Assert.DoesNotContain("ApplicationUserId", result.Profile.GetType().GetProperties().Select(p => p.Name));
        Assert.Equal(userId, repository.LastReadApplicationUserId);
        Assert.NotEqual(unrelated.BusinessName, result.Profile.BusinessName);
    }

    [Theory]
    [InlineData(SupplierApprovalStatus.Pending)]
    [InlineData(SupplierApprovalStatus.Rejected)]
    public async Task IneligibleSupplierCannotReadOrUpdateProfile(SupplierApprovalStatus status)
    {
        var userId = Guid.NewGuid();
        var supplier = CreateSupplier(userId, status);
        var repository = new ProfileRepository([supplier]);
        var service = CreateService(repository);

        var read = await service.GetOwnProfileAsync(Principal(userId), default);
        var update = await service.UpdateOwnProfileAsync(Principal(userId), ValidRequest(), supplier.RowVersion, default);

        Assert.Equal(SupplierProfileOperationOutcome.AccessDenied, read.Outcome);
        Assert.Equal(SupplierProfileOperationOutcome.AccessDenied, update.Outcome);
        Assert.Equal(0, repository.SaveChangesCount);
    }

    [Fact]
    public async Task UpdateChangesOnlyAllowedFieldsAndSavesOnce()
    {
        var userId = Guid.NewGuid();
        var supplier = CreateSupplier(userId, SupplierApprovalStatus.Approved);
        var repository = new ProfileRepository([supplier]);
        var service = CreateService(repository);
        var originalProtectedValues = ProtectedValues(supplier);

        var result = await service.UpdateOwnProfileAsync(
            Principal(userId), ValidRequest(), supplier.RowVersion, default);

        Assert.Equal(SupplierProfileOperationOutcome.Succeeded, result.Outcome);
        Assert.Equal(1, repository.SaveChangesCount);
        Assert.Equal("0771112222", supplier.Phone);
        Assert.Equal("Galle", supplier.District);
        Assert.Equal("New description", supplier.CompanyDescription);
        Assert.Equal("new@example.test", supplier.BusinessOfficialMail);
        Assert.Equal("5 New Street", supplier.BusinessAddress);
        Assert.Equal("Galle", supplier.CityOrTown);
        Assert.Equal("6 Home Street", supplier.OwnerResidentialAddress);
        Assert.Equal(originalProtectedValues, ProtectedValues(supplier));
    }

    [Fact]
    public async Task NoOpUpdateDoesNotSaveAndRetainsRowVersion()
    {
        var userId = Guid.NewGuid();
        var supplier = CreateSupplier(userId, SupplierApprovalStatus.Approved);
        var repository = new ProfileRepository([supplier]);
        var service = CreateService(repository);
        var request = new UpdateSupplierProfileRequest
        {
            Phone = supplier.Phone,
            District = supplier.District,
            CompanyDescription = supplier.CompanyDescription,
            BusinessOfficialMail = supplier.BusinessOfficialMail!,
            BusinessAddress = supplier.BusinessAddress,
            CityOrTown = supplier.CityOrTown!,
            OwnerResidentialAddress = supplier.OwnerResidentialAddress!
        };

        var result = await service.UpdateOwnProfileAsync(Principal(userId), request, supplier.RowVersion, default);

        Assert.Equal(SupplierProfileOperationOutcome.Succeeded, result.Outcome);
        Assert.Equal(0, repository.SaveChangesCount);
        Assert.Equal(supplier.RowVersion, result.RowVersion);
    }

    [Fact]
    public async Task StaleOrDatabaseConcurrencyConflictReturnsPreconditionFailedWithoutRetry()
    {
        var userId = Guid.NewGuid();
        var supplier = CreateSupplier(userId, SupplierApprovalStatus.Approved);
        var expected = supplier.RowVersion.ToArray();
        var repository = new ProfileRepository([supplier]) { ThrowConcurrencyOnSave = true };
        var service = CreateService(repository);

        var stale = await service.UpdateOwnProfileAsync(Principal(userId), ValidRequest(), [9, 9, 9, 9, 9, 9, 9, 9], default);
        var conflict = await service.UpdateOwnProfileAsync(Principal(userId), ValidRequest(), expected, default);

        Assert.Equal(SupplierProfileOperationOutcome.PreconditionFailed, stale.Outcome);
        Assert.Equal(SupplierProfileOperationOutcome.PreconditionFailed, conflict.Outcome);
        Assert.Equal(1, repository.SaveChangesCount);
    }

    [Fact]
    public async Task MissingJwtSubjectReturnsUnauthenticated()
    {
        var repository = new ProfileRepository([]);
        var service = CreateService(repository);
        var principal = new ClaimsPrincipal(new ClaimsIdentity([], "Bearer"));

        var result = await service.GetOwnProfileAsync(principal, default);

        Assert.Equal(SupplierProfileOperationOutcome.Unauthenticated, result.Outcome);
    }

    [Fact]
    public async Task MissingProfileIsReportedAsNotFound()
    {
        var userId = Guid.NewGuid();
        var repository = new ProfileRepository([]);
        var service = CreateService(repository);

        var result = await service.GetOwnProfileAsync(Principal(userId), default);

        Assert.Equal(SupplierProfileOperationOutcome.NotFound, result.Outcome);
    }

    private static SupplierProfileService CreateService(ProfileRepository repository)
    {
        return new SupplierProfileService(
            new StubIdentityService(repository),
            new SupplierEligibilityService(),
            repository);
    }

    private static SupplierEntity CreateSupplier(Guid userId, SupplierApprovalStatus status)
    {
        var supplier = new SupplierEntity
        {
            ApplicationUserId = userId,
            BusinessName = $"Protected Business {userId:N}",
            OwnerContactName = "Protected Owner",
            Phone = "0111234567",
            District = "Colombo",
            CompanyDescription = "Old description",
            BusinessRegistrationNumber = "BR-123",
            BusinessType = "Retail",
            BusinessOfficialMail = "old@example.test",
            BusinessAddress = "1 Old Street",
            CityOrTown = "Colombo",
            OwnerResidentialAddress = "2 Old Street",
            OwnerNicNumber = "199001234567",
            OwnerMobileNumber = "0771234567"
        };
        typeof(SupplierEntity).GetProperty(nameof(SupplierEntity.Id))!.SetValue(supplier, 7);
        typeof(SupplierEntity).GetProperty(nameof(SupplierEntity.RowVersion))!
            .SetValue(supplier, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });
        if (status == SupplierApprovalStatus.Approved)
        {
            supplier.Approve();
        }
        else if (status == SupplierApprovalStatus.Rejected)
        {
            supplier.Reject("Review required.");
        }

        return supplier;
    }

    private static UpdateSupplierProfileRequest ValidRequest() => new()
    {
        Phone = "0771112222",
        District = "Galle",
        CompanyDescription = "New description",
        BusinessOfficialMail = "new@example.test",
        BusinessAddress = "5 New Street",
        CityOrTown = "Galle",
        OwnerResidentialAddress = "6 Home Street"
    };

    private static ClaimsPrincipal Principal(Guid userId) => new(
        new ClaimsIdentity(
        [new Claim(JwtOptions.SubjectClaimType, userId.ToString("D"))], "Bearer"));

    private static object ProtectedValues(SupplierEntity supplier) => new
    {
        supplier.BusinessName,
        supplier.OwnerContactName,
        supplier.BusinessRegistrationNumber,
        supplier.BusinessType,
        supplier.OwnerNicNumber,
        supplier.OwnerMobileNumber,
        supplier.ApplicationUserId,
        supplier.ApprovalStatus,
        supplier.RejectionReason
    };

    private sealed class StubIdentityService(ProfileRepository repository) : ISupplierIdentityService
    {
        public async Task<SupplierIdentityResult> ResolveAsync(
            ClaimsPrincipal principal,
            CancellationToken cancellationToken)
        {
            var subject = principal.FindFirst(JwtOptions.SubjectClaimType)?.Value;
            if (!Guid.TryParse(subject, out var userId))
            {
                return new SupplierIdentityResult { Status = SupplierIdentityStatus.MissingSubject };
            }

            var supplier = await repository.GetByApplicationUserIdAsync(userId, cancellationToken);
            return supplier is null
                ? new SupplierIdentityResult { Status = SupplierIdentityStatus.ProfileNotFound }
                : new SupplierIdentityResult
                {
                    Status = SupplierIdentityStatus.Resolved,
                    ApplicationUserId = userId,
                    SupplierId = supplier.Id,
                    ApprovalStatus = supplier.ApprovalStatus
                };
        }
    }

    private sealed class ProfileRepository(IEnumerable<SupplierEntity> suppliers) : ISupplierRepository
    {
        private readonly List<SupplierEntity> _suppliers = suppliers.ToList();
        public Guid? LastReadApplicationUserId { get; private set; }
        public int SaveChangesCount { get; private set; }
        public bool ThrowConcurrencyOnSave { get; init; }

        public Task<IReadOnlyList<SupplierEntity>> GetPendingAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<SupplierEntity>>([]);

        public Task<(int TotalCount, IReadOnlyList<AdminSupplierListItemResponse> Items)> GetAdminPageAsync(
            AdminSupplierListQuery query, CancellationToken cancellationToken) =>
            Task.FromResult((0, (IReadOnlyList<AdminSupplierListItemResponse>)Array.Empty<AdminSupplierListItemResponse>()));

        public Task<AdminSupplierDetailsResponse?> GetAdminDetailsAsync(
            int supplierId, CancellationToken cancellationToken) => Task.FromResult<AdminSupplierDetailsResponse?>(null);

        public Task<SupplierEntity?> GetByApplicationUserIdAsync(Guid applicationUserId, CancellationToken cancellationToken)
        {
            LastReadApplicationUserId = applicationUserId;
            return Task.FromResult(_suppliers.SingleOrDefault(row => row.ApplicationUserId == applicationUserId));
        }

        public Task<SupplierEntity?> GetTrackedByApplicationUserIdAsync(Guid applicationUserId, CancellationToken cancellationToken) =>
            GetByApplicationUserIdAsync(applicationUserId, cancellationToken);

        public Task<SupplierEntity?> GetByIdAsync(int supplierId, CancellationToken cancellationToken) =>
            Task.FromResult(_suppliers.SingleOrDefault(row => row.Id == supplierId));

        public Task<bool> ExistsByIdAsync(int supplierId, CancellationToken cancellationToken) =>
            Task.FromResult(_suppliers.Any(row => row.Id == supplierId));

        public Task<SupplierEntity?> GetTrackedByIdAsync(int supplierId, CancellationToken cancellationToken) =>
            GetByIdAsync(supplierId, cancellationToken);

        public Task<SupplierEntity> AddAsync(SupplierEntity supplier, CancellationToken cancellationToken) =>
            Task.FromResult(supplier);

        public Task<int> SaveChangesAsync(CancellationToken cancellationToken)
        {
            SaveChangesCount++;
            if (ThrowConcurrencyOnSave)
            {
                throw new DbUpdateConcurrencyException("Synthetic RowVersion conflict.");
            }

            return Task.FromResult(1);
        }

        public Task<SupplierEntity?> ReplaceCollectionInformationAsync(
            Guid applicationUserId, long tokenVersion, string address, string district, string? instructions,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(_suppliers.SingleOrDefault(row =>
                row.ApplicationUserId == applicationUserId &&
                row.ApplicationUser.TokenVersion == tokenVersion));
        }
        public Task<(SupplierEntity? Supplier, bool VersionConflict)> ReplaceCollectionInformationVersionedAsync(
            Guid applicationUserId, long tokenVersion, byte[] expectedRowVersion, string address, string district,
            string? instructions, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var supplier = _suppliers.SingleOrDefault(row => row.ApplicationUserId == applicationUserId &&
                row.ApplicationUser.TokenVersion == tokenVersion && row.ApprovalStatus == SupplierApprovalStatus.Approved);
            return Task.FromResult((supplier is not null && supplier.RowVersion.SequenceEqual(expectedRowVersion) ? supplier : null,
                supplier is not null && !supplier.RowVersion.SequenceEqual(expectedRowVersion)));
        }
        public Task<SupplierEntity?> GetCollectionInformationAsync(
            Guid applicationUserId, long tokenVersion, CancellationToken cancellationToken) =>
            Task.FromResult(_suppliers.SingleOrDefault(row => row.ApplicationUserId == applicationUserId &&
                row.ApplicationUser.TokenVersion == tokenVersion && row.ApprovalStatus == SupplierApprovalStatus.Approved));
        public Task<int> SaveReviewAsync(SupplierReviewHistory history, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    [Fact]
    public async Task GetPreservesMissingLegacyProfileFieldsAsJsonNull()
    {
        var userId = Guid.NewGuid();
        var supplier = CreateSupplier(userId, SupplierApprovalStatus.Approved);
        supplier.BusinessOfficialMail = null;
        supplier.CityOrTown = null;
        supplier.OwnerResidentialAddress = null;
        var repository = new ProfileRepository([supplier]);
        var service = CreateService(repository);

        var result = await service.GetOwnProfileAsync(Principal(userId), default);

        Assert.Equal(SupplierProfileOperationOutcome.Succeeded, result.Outcome);
        Assert.Null(result.Profile!.BusinessOfficialMail);
        Assert.Null(result.Profile.CityOrTown);
        Assert.Null(result.Profile.OwnerResidentialAddress);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(result.Profile, JsonSerializerOptions.Web));
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("businessOfficialMail").ValueKind);
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("cityOrTown").ValueKind);
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("ownerResidentialAddress").ValueKind);
    }
}
