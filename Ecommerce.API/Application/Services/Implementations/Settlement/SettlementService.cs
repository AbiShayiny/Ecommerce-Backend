using Ecommerce_Backend.Application.DTOs.Settlement;
using Ecommerce_Backend.Application.Repositories.Interfaces.Settlement;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Settlement;
using Ecommerce_Backend.Domain.Enums.Settlement;

namespace Ecommerce_Backend.Application.Services.Implementations.Settlement;

public sealed class SettlementService(ISettlementRepository settlements) : ISettlementService
{
    public async Task<SettlementPageResponse?> ListSupplierAsync(
        AuthenticatedJwtAccount account, SettlementListQuery query, CancellationToken cancellationToken)
    {
        var supplierId = await settlements.FindApprovedSupplierIdAsync(account, cancellationToken);
        return supplierId is null
            ? null
            : await settlements.ListSupplierAsync(supplierId.Value, query, cancellationToken);
    }

    public async Task<SettlementDetailsResponse?> GetSupplierAsync(
        AuthenticatedJwtAccount account, Guid settlementId, CancellationToken cancellationToken)
    {
        var supplierId = await settlements.FindApprovedSupplierIdAsync(account, cancellationToken);
        return supplierId is null
            ? null
            : await settlements.GetSupplierAsync(settlementId, supplierId.Value, cancellationToken);
    }

    public async Task<SettlementPageResponse?> ListAdminAsync(
        AuthenticatedJwtAccount account, AdminSettlementListQuery query, CancellationToken cancellationToken)
    {
        if (!await settlements.IsCurrentAdminAsync(account, cancellationToken)) return null;
        return await settlements.ListAdminAsync(query, cancellationToken);
    }

    public async Task<SettlementDetailsResponse?> GetAdminAsync(
        AuthenticatedJwtAccount account, Guid settlementId, CancellationToken cancellationToken)
    {
        if (!await settlements.IsCurrentAdminAsync(account, cancellationToken)) return null;
        return await settlements.GetAdminAsync(settlementId, cancellationToken);
    }

    public async Task<SettlementMutationResult> TransitionAsync(
        AuthenticatedJwtAccount account, Guid settlementId, SettlementStatus target,
        CancellationToken cancellationToken)
    {
        if (!await settlements.IsCurrentAdminAsync(account, cancellationToken))
        {
            return new(SettlementMutationStatus.NotFound);
        }

        return await settlements.TransitionAsync(settlementId, target, cancellationToken);
    }
}
