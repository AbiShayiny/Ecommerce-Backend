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

    /// <summary>Returns committed orders for this buyer and key, or null when the outcome is unresolved.</summary>
    Task<CheckoutResponse?> FindCommittedAsync(Guid buyerUserId, Guid idempotencyKey, CancellationToken cancellationToken);
}

public enum CheckoutStatus
{
    Succeeded,
    InvalidRequest,
    IneligibleBuyer,
    CartUnavailable,
    Conflict,
    CurrencyUnavailable
}

public sealed record CheckoutResult(CheckoutStatus Status, CheckoutResponse? Checkout = null);
