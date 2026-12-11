using Ecommerce_Backend.Application.DTOs.Order;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Order;

public interface IOrderProgressRepository
{
    Task<OrderProgressResult> StartPreparingAsync(
        Guid orderId, AuthenticatedJwtAccount account, Guid sessionId, CancellationToken cancellationToken);
}

public sealed record OrderProgressResult(OrderProgressOutcome Outcome, OrderProgressResponse? Details = null);

public enum OrderProgressOutcome
{
    Success,
    Ineligible,
    NotFound,
    PickupHistoryUnknown,
    PaymentRecordInconsistent,
    InvalidFulfillmentTransition
}
