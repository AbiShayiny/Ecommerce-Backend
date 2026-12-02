using Ecommerce_Backend.Application.Repositories.Interfaces.Pickup;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Pickup;
using Ecommerce_Backend.Domain.Entities.Order;

namespace Ecommerce_Backend.Application.Services.Implementations.Pickup;

public sealed class PickupWriteService(IPickupWriteRepository repository) : IPickupWriteService
{
    public Task<PickupWriteResult> MarkReadyAsync(
        Guid orderId, AuthenticatedJwtAccount account, CancellationToken cancellationToken) =>
        repository.ExecuteForOwnedOrderAsync(orderId, account,
            order => ToResult(order, order.MarkReadyForPickup(DateTimeOffset.UtcNow)), cancellationToken);

    public Task<PickupWriteResult> ConfirmCollectionAsync(
        Guid orderId, AuthenticatedJwtAccount account, CancellationToken cancellationToken) =>
        repository.ExecuteForOwnedOrderAsync(orderId, account,
            order => ToResult(order, order.ConfirmCollection(DateTimeOffset.UtcNow)), cancellationToken);

    private static PickupWriteResult ToResult(Order order, PickupTransition outcome) =>
        outcome switch
        {
            PickupTransition.Applied => Success(PickupWriteOutcome.Applied, order),
            PickupTransition.AlreadyApplied => Success(PickupWriteOutcome.AlreadyApplied, order),
            PickupTransition.PickupHistoryUnknown => new(PickupWriteOutcome.PickupHistoryUnknown),
            PickupTransition.PaymentRecordInconsistent => new(PickupWriteOutcome.PaymentRecordInconsistent),
            PickupTransition.LocationUnavailable => new(PickupWriteOutcome.LocationUnavailable),
            PickupTransition.PaymentRequired => new(PickupWriteOutcome.PaymentRequired),
            PickupTransition.NotReady => new(PickupWriteOutcome.NotReady),
            _ => throw new InvalidOperationException("Unexpected Pickup transition outcome.")
        };

    private static PickupWriteResult Success(PickupWriteOutcome outcome, Order order) =>
        new(outcome, new(order.Id,
            Order.GetPickupStatus(order.IsPickupEnrolled, order.ReadyAtUtc, order.CollectedAtUtc).ToString(),
            order.ReadyAtUtc?.UtcDateTime, order.CollectedAtUtc?.UtcDateTime));
}
