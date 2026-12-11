using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Domain.Entities.Supplier;

namespace Ecommerce_Backend.Application.Services.Interfaces.Supplier;

public interface ISupplierReapplicationPersistence
{
    Task<SupplierReapplicationPersistenceResult> FinalizeAsync(
        int supplierId,
        Guid applicationUserId,
        ReapplySupplierRequest request,
        SupplierRegistrationOperation operation,
        SupplierRegistrationOperationLockToken ownershipToken,
        CancellationToken cancellationToken);
}

public enum SupplierReapplicationPersistenceOutcome
{
    Accepted = 1,
    InvalidCategories = 2,
    InvalidDocuments = 3,
    IneligibleAccount = 4,
    InvalidStatus = 5,
    Conflict = 6,
    Busy = 7
}

public sealed record SupplierReapplicationPersistenceResult(
    SupplierReapplicationPersistenceOutcome Outcome,
    DateTime? ReappliedAtUtc = null);
