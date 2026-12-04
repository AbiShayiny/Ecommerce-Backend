using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Microsoft.EntityFrameworkCore;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce_Backend.Application.Services.Implementations.Supplier;

public sealed class SupplierManagementService : ISupplierManagementService
{
    private readonly ISupplierRepository _repository;

    public SupplierManagementService(ISupplierRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        _repository = repository;
    }

    public async Task<IReadOnlyList<SupplierManagementResponse>> GetPendingAsync(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var suppliers = await _repository.GetPendingAsync(cancellationToken);
        return suppliers.Select(Map).ToArray();
    }

    public async Task<AdminSupplierListResponse> GetAdminListAsync(
        AdminSupplierListQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        var (totalCount, items) = await _repository.GetAdminPageAsync(query, cancellationToken);
        var totalPages = totalCount == 0
            ? 0
            : (int)(((long)totalCount + query.PageSize - 1) / query.PageSize);

        return new AdminSupplierListResponse
        {
            Items = items,
            Page = query.Page,
            PageSize = query.PageSize,
            TotalCount = totalCount,
            TotalPages = totalPages,
            HasPreviousPage = query.Page > 1,
            HasNextPage = query.Page < totalPages
        };
    }

    public Task<AdminSupplierDetailsResponse?> GetAdminDetailsAsync(
        int supplierId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return supplierId <= 0
            ? Task.FromResult<AdminSupplierDetailsResponse?>(null)
            : _repository.GetAdminDetailsAsync(supplierId, cancellationToken);
    }

    public async Task<SupplierManagementResult> ApproveAsync(
        int supplierId, Guid reviewerAdminId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateReviewerId(reviewerAdminId);
        var supplier = await GetTrackedSupplierAsync(supplierId, cancellationToken);
        if (supplier is null)
        {
            return NotFound();
        }

        if (supplier.ApprovalStatus is not (SupplierApprovalStatus.Pending or SupplierApprovalStatus.Rejected))
        {
            return InvalidStatus();
        }

        var previousStatus = supplier.ApprovalStatus;
        supplier.Approve();
        var history = SupplierReviewHistory.Create(
            supplier.Id,
            previousStatus,
            supplier.ApprovalStatus,
            rejectionReason: null,
            reviewerAdminId,
            DateTime.UtcNow);

        try
        {
            await _repository.SaveReviewAsync(history, cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ConcurrencyConflict();
        }

        return Success(Map(supplier));
    }

    public async Task<SupplierManagementResult> RejectAsync(
        int supplierId, string rejectionReason, Guid reviewerAdminId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateReviewerId(reviewerAdminId);
        var supplier = await GetTrackedSupplierAsync(supplierId, cancellationToken);
        if (supplier is null)
        {
            return NotFound();
        }

        if (supplier.ApprovalStatus != SupplierApprovalStatus.Pending)
        {
            return InvalidStatus();
        }

        var previousStatus = supplier.ApprovalStatus;
        supplier.Reject(rejectionReason);
        var history = SupplierReviewHistory.Create(
            supplier.Id,
            previousStatus,
            supplier.ApprovalStatus,
            supplier.RejectionReason,
            reviewerAdminId,
            DateTime.UtcNow);

        try
        {
            await _repository.SaveReviewAsync(history, cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ConcurrencyConflict();
        }

        return Success(Map(supplier));
    }

    private static void ValidateReviewerId(Guid reviewerAdminId)
    {
        if (reviewerAdminId == Guid.Empty)
        {
            throw new ArgumentException("An authenticated Admin reviewer is required.", nameof(reviewerAdminId));
        }
    }

    private Task<SupplierEntity?> GetTrackedSupplierAsync(
        int supplierId, CancellationToken cancellationToken)
    {
        return supplierId <= 0
            ? Task.FromResult<SupplierEntity?>(null)
            : _repository.GetTrackedByIdAsync(supplierId, cancellationToken);
    }

    private static SupplierManagementResult Success(SupplierManagementResponse response) => new()
    {
        Outcome = SupplierManagementOutcome.Succeeded,
        Response = response
    };

    private static SupplierManagementResult NotFound() => new()
    {
        Outcome = SupplierManagementOutcome.NotFound
    };

    private static SupplierManagementResult InvalidStatus() => new()
    {
        Outcome = SupplierManagementOutcome.InvalidStatus
    };

    private static SupplierManagementResult ConcurrencyConflict() => new()
    {
        Outcome = SupplierManagementOutcome.ConcurrencyConflict
    };

    private static SupplierManagementResponse Map(SupplierEntity supplier) => new()
    {
        Id = supplier.Id,
        Email = supplier.ApplicationUser.Email ?? string.Empty,
        BusinessName = supplier.BusinessName,
        OwnerContactName = supplier.OwnerContactName,
        Phone = supplier.Phone,
        District = supplier.District,
        CompanyDescription = supplier.CompanyDescription,
        BusinessRegistrationNumber = supplier.BusinessRegistrationNumber,
        BusinessType = supplier.BusinessType,
        BusinessOfficialMail = supplier.BusinessOfficialMail,
        BusinessAddress = supplier.BusinessAddress,
        CityOrTown = supplier.CityOrTown,
        OwnerMobileNumber = supplier.OwnerMobileNumber,
        ApprovalStatus = supplier.ApprovalStatus,
        RejectionReason = supplier.RejectionReason
    };
}
