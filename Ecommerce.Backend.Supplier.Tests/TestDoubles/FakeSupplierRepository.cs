using Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;
using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Microsoft.EntityFrameworkCore;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce.Backend.Supplier.Tests.TestDoubles;

internal sealed class FakeSupplierRepository(IEnumerable<SupplierEntity>? suppliers = null) : ISupplierRepository
{
    private readonly List<SupplierEntity> _suppliers = suppliers?.ToList() ?? [];
    private readonly List<SupplierReviewHistory> _reviewHistory = [];

    internal int SaveChangesCount { get; private set; }
    internal int SaveReviewCalls { get; private set; }
    internal bool ThrowConcurrencyOnReviewSave { get; set; }
    internal IReadOnlyList<SupplierReviewHistory> ReviewHistory => _reviewHistory;

    public Task<IReadOnlyList<SupplierEntity>> GetPendingAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<SupplierEntity> pending = _suppliers
            .Where(supplier => supplier.ApprovalStatus == SupplierApprovalStatus.Pending)
            .OrderBy(supplier => supplier.BusinessName)
            .ThenBy(supplier => supplier.Id)
            .ToArray();
        return Task.FromResult(pending);
    }

    public Task<(int TotalCount, IReadOnlyList<AdminSupplierListItemResponse> Items)> GetAdminPageAsync(
        AdminSupplierListQuery query,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var filtered = _suppliers.AsEnumerable();
        if (!string.IsNullOrWhiteSpace(query.BusinessName))
        {
            filtered = filtered.Where(supplier => supplier.BusinessName.StartsWith(
                query.BusinessName.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(query.AccountEmail))
        {
            filtered = filtered.Where(supplier => supplier.ApplicationUser.Email?.StartsWith(
                query.AccountEmail.Trim(), StringComparison.OrdinalIgnoreCase) == true);
        }

        if (query.ApprovalStatus is { } status)
        {
            filtered = filtered.Where(supplier => supplier.ApprovalStatus == status);
        }

        if (query.IsActive is { } active)
        {
            filtered = filtered.Where(supplier => supplier.ApplicationUser.IsActive == active);
        }

        var ordered = filtered.OrderBy(supplier => supplier.BusinessName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(supplier => supplier.Id)
            .ToArray();
        var totalCount = ordered.Length;
        var offset = (long)(query.Page - 1) * query.PageSize;
        IReadOnlyList<AdminSupplierListItemResponse> items = offset >= totalCount
            ? []
            : ordered.Skip((int)offset).Take(query.PageSize).Select(supplier => new AdminSupplierListItemResponse
            {
                Id = supplier.Id,
                AccountEmail = supplier.ApplicationUser.Email ?? string.Empty,
                BusinessName = supplier.BusinessName,
                BusinessRegistrationNumber = supplier.BusinessRegistrationNumber,
                BusinessType = supplier.BusinessType,
                OwnerContactName = supplier.OwnerContactName,
                Phone = supplier.Phone,
                BusinessOfficialMail = supplier.BusinessOfficialMail,
                District = supplier.District,
                ApprovalStatus = supplier.ApprovalStatus,
                IsActive = supplier.ApplicationUser.IsActive
            }).ToArray();

        return Task.FromResult((totalCount, items));
    }

    public Task<AdminSupplierDetailsResponse?> GetAdminDetailsAsync(
        int supplierId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var supplier = _suppliers.SingleOrDefault(candidate => candidate.Id == supplierId);
        if (supplier is null)
        {
            return Task.FromResult<AdminSupplierDetailsResponse?>(null);
        }

        IReadOnlyList<AdminSupplierReviewHistoryResponse> history = _reviewHistory
            .Where(record => record.SupplierId == supplierId)
            .OrderBy(record => record.ReviewedAtUtc)
            .ThenBy(record => record.Id)
            .Select(record => new AdminSupplierReviewHistoryResponse
            {
                PreviousApprovalStatus = record.PreviousApprovalStatus,
                ResultingApprovalStatus = record.ResultingApprovalStatus,
                RejectionReason = record.RejectionReason,
                ReviewedByAdminId = record.ReviewedByAdminId,
                ReviewedAtUtc = record.ReviewedAtUtc
            }).ToArray();

        return Task.FromResult<AdminSupplierDetailsResponse?>(new AdminSupplierDetailsResponse
        {
            Id = supplier.Id,
            AccountEmail = supplier.ApplicationUser.Email ?? string.Empty,
            IsActive = supplier.ApplicationUser.IsActive,
            ApprovalStatus = supplier.ApprovalStatus,
            RejectionReason = supplier.RejectionReason,
            BusinessName = supplier.BusinessName,
            BusinessRegistrationNumber = supplier.BusinessRegistrationNumber,
            BusinessType = supplier.BusinessType,
            BusinessOfficialMail = supplier.BusinessOfficialMail,
            BusinessAddress = supplier.BusinessAddress,
            District = supplier.District,
            CityOrTown = supplier.CityOrTown,
            CompanyDescription = supplier.CompanyDescription,
            OwnerContactName = supplier.OwnerContactName,
            Phone = supplier.Phone,
            OwnerMobileNumber = supplier.OwnerMobileNumber,
            ReviewHistory = history
        });
    }

    public Task<SupplierEntity?> GetByApplicationUserIdAsync(Guid applicationUserId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_suppliers.SingleOrDefault(supplier => supplier.ApplicationUserId == applicationUserId));
    }

    public Task<SupplierEntity?> GetTrackedByApplicationUserIdAsync(Guid applicationUserId, CancellationToken cancellationToken)
    {
        return GetByApplicationUserIdAsync(applicationUserId, cancellationToken);
    }

    public Task<SupplierEntity?> GetByIdAsync(int supplierId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_suppliers.SingleOrDefault(supplier => supplier.Id == supplierId));
    }

    public Task<bool> ExistsByIdAsync(int supplierId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_suppliers.Any(supplier => supplier.Id == supplierId));
    }

    public Task<SupplierEntity?> GetTrackedByIdAsync(int supplierId, CancellationToken cancellationToken)
    {
        return GetByIdAsync(supplierId, cancellationToken);
    }

    public Task<SupplierEntity?> ReplaceCollectionInformationAsync(
        Guid applicationUserId, long tokenVersion, string address, string district, string? instructions,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_suppliers.SingleOrDefault(supplier =>
            supplier.ApplicationUserId == applicationUserId &&
            supplier.ApplicationUser.TokenVersion == tokenVersion));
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
        Guid applicationUserId, long tokenVersion, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_suppliers.SingleOrDefault(row => row.ApplicationUserId == applicationUserId &&
            row.ApplicationUser.TokenVersion == tokenVersion && row.ApprovalStatus == SupplierApprovalStatus.Approved));
    }

    public Task<SupplierEntity> AddAsync(SupplierEntity supplier, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _suppliers.Add(supplier);
        return Task.FromResult(supplier);
    }

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        SaveChangesCount++;
        return Task.FromResult(1);
    }

    public Task<int> SaveReviewAsync(
        SupplierReviewHistory history, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        SaveReviewCalls++;
        if (ThrowConcurrencyOnReviewSave)
        {
            throw new DbUpdateConcurrencyException("Simulated stale Supplier RowVersion.");
        }

        _reviewHistory.Add(history);
        SaveChangesCount++;
        return Task.FromResult(1);
    }

    internal static SupplierEntity CreateSupplier(
        int id, SupplierApprovalStatus status, string email, string? rejectionReason = null,
        Guid? applicationUserId = null)
    {
        var supplier = new SupplierEntity
        {
            ApplicationUserId = applicationUserId ?? Guid.NewGuid(),
            BusinessName = $"Business {id}",
            OwnerContactName = "Owner",
            Phone = "0111234567",
            District = "Colombo",
            BusinessRegistrationNumber = $"BR-{id}",
            BusinessType = "Retail",
            BusinessOfficialMail = "business@example.test",
            BusinessAddress = "1 Main Street",
            CityOrTown = "Colombo",
            OwnerResidentialAddress = "2 Main Street",
            OwnerNicNumber = "123456789V",
            OwnerMobileNumber = "0771234567"
        };
        typeof(SupplierEntity).GetProperty(nameof(SupplierEntity.Id))!.SetValue(supplier, id);

        switch (status)
        {
            case SupplierApprovalStatus.Pending:
                break;
            case SupplierApprovalStatus.Approved:
                supplier.Approve();
                break;
            case SupplierApprovalStatus.Rejected:
                supplier.Reject(rejectionReason ?? "Review required.");
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(status));
        }

        typeof(SupplierEntity).GetProperty(nameof(SupplierEntity.ApplicationUser))!
            .SetValue(supplier, new ApplicationUser
            {
                Email = email,
                NormalizedEmail = email.ToUpperInvariant(),
                IsActive = true
            });
        return supplier;
    }
}
