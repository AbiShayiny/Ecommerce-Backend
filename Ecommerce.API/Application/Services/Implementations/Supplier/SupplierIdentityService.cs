using System.Security.Claims;
using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Ecommerce_Backend.Configuration;

namespace Ecommerce_Backend.Application.Services.Implementations.Supplier;

public sealed class SupplierIdentityService : ISupplierIdentityService
{
    private readonly ISupplierRepository _repository;

    public SupplierIdentityService(ISupplierRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        _repository = repository;
    }

    public async Task<SupplierIdentityResult> ResolveAsync(
        ClaimsPrincipal principal,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        cancellationToken.ThrowIfCancellationRequested();

        if (principal.Identity?.IsAuthenticated != true)
        {
            return new SupplierIdentityResult { Status = SupplierIdentityStatus.Unauthenticated };
        }

        var subject = principal.FindFirst(JwtOptions.SubjectClaimType)?.Value;
        if (subject is null)
        {
            return new SupplierIdentityResult { Status = SupplierIdentityStatus.MissingSubject };
        }

        if (!Guid.TryParse(subject, out var applicationUserId) || applicationUserId == Guid.Empty)
        {
            return new SupplierIdentityResult { Status = SupplierIdentityStatus.InvalidSubject };
        }

        var supplier = await _repository.GetByApplicationUserIdAsync(applicationUserId, cancellationToken);
        if (supplier is null)
        {
            return new SupplierIdentityResult { Status = SupplierIdentityStatus.ProfileNotFound };
        }

        return new SupplierIdentityResult
        {
            Status = SupplierIdentityStatus.Resolved,
            ApplicationUserId = supplier.ApplicationUserId,
            SupplierId = supplier.Id,
            ApprovalStatus = supplier.ApprovalStatus
        };
    }
}
