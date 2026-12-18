using Ecommerce_Backend.Application.DTOs.Cart;

namespace Ecommerce_Backend.Application.Services.Interfaces.Cart;

public interface ICheckoutService
{
    /// <summary>
    /// Checks out the authenticated Buyer's persisted cart. A successful operation
    /// consumes the checked-out cart contents, updates stock, and commits all
    /// Supplier orders and their unpaid payments together.
    /// </summary>
    Task<CheckoutResult> CheckoutAsync(
        Guid buyerUserId, Guid idempotencyKey, CheckoutRequest request, CancellationToken cancellationToken);

    Task<CheckoutOutcomeResponse> GetOutcomeAsync(Guid buyerUserId, Guid idempotencyKey, CancellationToken cancellationToken);
}

public enum CheckoutStatus
{
    Succeeded,
    InvalidRequest,
    IneligibleBuyer,
    CartUnavailable,
    Conflict,
    CurrencyUnavailable,
    OutcomeUnresolved
}

public sealed record CheckoutResult(CheckoutStatus Status, CheckoutResponse? Checkout = null);
