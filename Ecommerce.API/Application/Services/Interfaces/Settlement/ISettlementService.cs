using Ecommerce_Backend.Application.DTOs.Settlement;
using Ecommerce_Backend.Application.Repositories.Interfaces.Settlement;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Domain.Enums.Settlement;

namespace Ecommerce_Backend.Application.Services.Interfaces.Settlement;

public interface ISettlementService
{
    Task<SettlementPageResponse?> ListSupplierAsync(
        AuthenticatedJwtAccount account, SettlementListQuery query, CancellationToken cancellationToken);

    Task<SettlementDetailsResponse?> GetSupplierAsync(
        AuthenticatedJwtAccount account, Guid settlementId, CancellationToken cancellationToken);

    Task<SettlementPageResponse?> ListAdminAsync(
        AuthenticatedJwtAccount account, AdminSettlementListQuery query, CancellationToken cancellationToken);

    Task<SettlementDetailsResponse?> GetAdminAsync(
        AuthenticatedJwtAccount account, Guid settlementId, CancellationToken cancellationToken);

    Task<SettlementMutationResult> TransitionAsync(
        AuthenticatedJwtAccount account, Guid settlementId, SettlementStatus target,
        CancellationToken cancellationToken);
}
