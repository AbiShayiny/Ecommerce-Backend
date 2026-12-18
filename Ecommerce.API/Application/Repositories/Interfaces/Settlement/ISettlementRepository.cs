using Ecommerce_Backend.Application.DTOs.Settlement;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Domain.Enums.Settlement;
using Ecommerce_Backend.Domain.Entities.Settlement;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Settlement;

public interface ISettlementRepository : ISettlementWriter
{
    Task<int?> FindApprovedSupplierIdAsync(
        AuthenticatedJwtAccount account, CancellationToken cancellationToken);

    Task<SettlementPageResponse> ListSupplierAsync(
        int supplierId, SettlementListQuery query, CancellationToken cancellationToken);

    Task<SettlementDetailsResponse?> GetSupplierAsync(
        Guid settlementId, int supplierId, CancellationToken cancellationToken);

    Task<SettlementPageResponse> ListAdminAsync(
        AdminSettlementListQuery query, CancellationToken cancellationToken);

    Task<SettlementDetailsResponse?> GetAdminAsync(
        Guid settlementId, CancellationToken cancellationToken);

    Task<bool> IsCurrentAdminAsync(
        AuthenticatedJwtAccount account, CancellationToken cancellationToken);

    Task<SettlementMutationResult> TransitionAsync(
        Guid settlementId, SettlementStatus target, CancellationToken cancellationToken);
}

public enum SettlementMutationStatus
{
    Updated,
    AlreadyApplied,
    NotFound,
    InvalidTransition,
    Conflict
}

public sealed record SettlementMutationResult(
    SettlementMutationStatus Status,
    SettlementDetailsResponse? Settlement = null);
