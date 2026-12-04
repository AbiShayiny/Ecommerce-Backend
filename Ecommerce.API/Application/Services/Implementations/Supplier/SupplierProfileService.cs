using System.Security.Claims;
using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Microsoft.EntityFrameworkCore;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce_Backend.Application.Services.Implementations.Supplier;

public sealed class SupplierProfileService : ISupplierProfileService
{
    private readonly ISupplierIdentityService _identityService;
    private readonly ISupplierEligibilityService _eligibilityService;
    private readonly ISupplierRepository _repository;

    public SupplierProfileService(
        ISupplierIdentityService identityService,
        ISupplierEligibilityService eligibilityService,
        ISupplierRepository repository)
    {
        ArgumentNullException.ThrowIfNull(identityService);
        ArgumentNullException.ThrowIfNull(eligibilityService);
        ArgumentNullException.ThrowIfNull(repository);
        _identityService = identityService;
        _eligibilityService = eligibilityService;
        _repository = repository;
    }

    public async Task<SupplierProfileOperationResult> GetOwnProfileAsync(
        ClaimsPrincipal principal,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        cancellationToken.ThrowIfCancellationRequested();

        var resolved = await ResolveAllowedProfileAsync(
            principal, SupplierEligibilityOperation.AccessOwnProfile, tracked: false, cancellationToken);
        if (resolved.Outcome is not null)
        {
            return Failure(resolved.Outcome.Value);
        }

        return Success(resolved.Supplier!);
    }

    public async Task<SupplierProfileOperationResult> UpdateOwnProfileAsync(
        ClaimsPrincipal principal,
        UpdateSupplierProfileRequest request,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);
        cancellationToken.ThrowIfCancellationRequested();

        var resolved = await ResolveAllowedProfileAsync(
            principal, SupplierEligibilityOperation.UpdateOwnProfile, tracked: true, cancellationToken);
        if (resolved.Outcome is not null)
        {
            return Failure(resolved.Outcome.Value);
        }

        var supplier = resolved.Supplier!;
        if (!supplier.RowVersion.AsSpan().SequenceEqual(expectedRowVersion))
        {
            return Failure(SupplierProfileOperationOutcome.PreconditionFailed);
        }

        var description = string.IsNullOrWhiteSpace(request.CompanyDescription)
            ? null
            : request.CompanyDescription.Trim();
        var hasChanges =
            supplier.Phone != request.Phone.Trim() ||
            supplier.District != request.District.Trim() ||
            supplier.CompanyDescription != description ||
            supplier.BusinessOfficialMail != request.BusinessOfficialMail.Trim() ||
            supplier.BusinessAddress != request.BusinessAddress.Trim() ||
            supplier.CityOrTown != request.CityOrTown.Trim() ||
            supplier.OwnerResidentialAddress != request.OwnerResidentialAddress.Trim();

        if (hasChanges)
        {
            supplier.Phone = request.Phone.Trim();
            supplier.District = request.District.Trim();
            supplier.CompanyDescription = description;
            supplier.BusinessOfficialMail = request.BusinessOfficialMail.Trim();
            supplier.BusinessAddress = request.BusinessAddress.Trim();
            supplier.CityOrTown = request.CityOrTown.Trim();
            supplier.OwnerResidentialAddress = request.OwnerResidentialAddress.Trim();

            try
            {
                await _repository.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                return Failure(SupplierProfileOperationOutcome.PreconditionFailed);
            }
        }

        return Success(supplier);
    }

    private async Task<(SupplierEntity? Supplier, SupplierProfileOperationOutcome? Outcome)> ResolveAllowedProfileAsync(
        ClaimsPrincipal principal,
        SupplierEligibilityOperation operation,
        bool tracked,
        CancellationToken cancellationToken)
    {
        var identity = await _identityService.ResolveAsync(principal, cancellationToken);
        if (identity.Status == SupplierIdentityStatus.ProfileNotFound)
        {
            return (null, SupplierProfileOperationOutcome.NotFound);
        }

        if (identity.Status != SupplierIdentityStatus.Resolved || identity.ApplicationUserId is not Guid userId)
        {
            return (null, SupplierProfileOperationOutcome.Unauthenticated);
        }

        var supplier = tracked
            ? await _repository.GetTrackedByApplicationUserIdAsync(userId, cancellationToken)
            : await _repository.GetByApplicationUserIdAsync(userId, cancellationToken);
        if (supplier is null)
        {
            return (null, SupplierProfileOperationOutcome.NotFound);
        }

        // Evaluate the status read with the profile itself so a status change between JWT
        // validation and this query cannot authorize a stale profile update.
        var currentIdentity = new SupplierIdentityResult
        {
            Status = SupplierIdentityStatus.Resolved,
            ApplicationUserId = supplier.ApplicationUserId,
            SupplierId = supplier.Id,
            ApprovalStatus = supplier.ApprovalStatus
        };
        var eligibility = _eligibilityService.Evaluate(currentIdentity, operation);
        if (!eligibility.IsAllowed)
        {
            return (null, SupplierProfileOperationOutcome.AccessDenied);
        }

        return (supplier, null);
    }

    private static SupplierProfileOperationResult Success(SupplierEntity supplier) => new()
    {
        Outcome = SupplierProfileOperationOutcome.Succeeded,
        Profile = new SupplierProfileResponse
        {
            BusinessName = supplier.BusinessName,
            OwnerContactName = supplier.OwnerContactName,
            Phone = supplier.Phone,
            District = supplier.District,
            CompanyDescription = supplier.CompanyDescription,
            BusinessOfficialMail = supplier.BusinessOfficialMail,
            BusinessAddress = supplier.BusinessAddress,
            CityOrTown = supplier.CityOrTown,
            OwnerResidentialAddress = supplier.OwnerResidentialAddress
        },
        RowVersion = supplier.RowVersion.ToArray()
    };

    private static SupplierProfileOperationResult Failure(SupplierProfileOperationOutcome outcome) => new()
    {
        Outcome = outcome
    };
}
