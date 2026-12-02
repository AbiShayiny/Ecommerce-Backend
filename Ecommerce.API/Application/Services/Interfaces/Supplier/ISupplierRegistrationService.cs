using Ecommerce_Backend.Application.DTOs.Supplier;

namespace Ecommerce_Backend.Application.Services.Interfaces.Supplier;

public interface ISupplierRegistrationService
{
    Task<SupplierRegistrationResult> RegisterAsync(
        SupplierRegistrationRequest request,
        CancellationToken cancellationToken = default);
}

public enum SupplierRegistrationStatus
{
    Succeeded,
    DuplicateEmail,
    InvalidRequest
}

public sealed record SupplierRegistrationResult(
    SupplierRegistrationStatus Status,
    Guid? UserId = null);
