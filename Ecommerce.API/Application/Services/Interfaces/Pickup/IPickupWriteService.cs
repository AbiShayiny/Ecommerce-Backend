using Ecommerce_Backend.Application.DTOs.Pickup;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;

namespace Ecommerce_Backend.Application.Services.Interfaces.Pickup;

public interface IPickupWriteService
{
    Task<PickupWriteResult> MarkReadyAsync(
        Guid orderId, AuthenticatedJwtAccount account, CancellationToken cancellationToken);

    Task<PickupWriteResult> ConfirmCollectionAsync(
        Guid orderId, AuthenticatedJwtAccount account, CancellationToken cancellationToken);
}

public sealed record PickupWriteResult(PickupWriteOutcome Outcome, PickupTransitionResponse? Details = null);

public enum PickupWriteOutcome
{
    Applied,
    AlreadyApplied,
    Forbidden,
    NotFound,
    PickupHistoryUnknown,
    PaymentRecordInconsistent,
    LocationUnavailable,
    PaymentRequired,
    NotReady
}
