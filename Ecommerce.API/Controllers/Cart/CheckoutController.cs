using Ecommerce_Backend.Application.DTOs.Cart;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Cart;
using Ecommerce_Backend.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce_Backend.Controllers.Cart;

[ApiController]
[Authorize(Roles = UserRoles.Buyer)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class CheckoutController(ICheckoutService checkoutService) : ControllerBase
{
    [HttpGet("/api/checkout/outcome")]
    public async Task<IActionResult> Outcome(
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null) return Unauthorized();
        if (Request.Headers["Idempotency-Key"].Count != 1 ||
            !Guid.TryParseExact(idempotencyKey, "D", out var key) || key == Guid.Empty)
            return Problem(statusCode: 400, title: "Supply one non-empty UUID as Idempotency-Key.");

        var checkout = await checkoutService.FindCommittedAsync(account.UserId, key, cancellationToken);
        // An absent result never proves that an in-flight checkout cannot commit later.
        return Ok(new { status = checkout is null ? "unresolved" : "committed", checkout });
    }

    [HttpPost("/api/checkout")]
    public async Task<ActionResult<CheckoutResponse>> Checkout(
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromBody] CheckoutRequest request, CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null)
        {
            return Unauthorized();
        }

        if (Request.Headers["Idempotency-Key"].Count != 1 ||
            !Guid.TryParseExact(idempotencyKey, "D", out var key) || key == Guid.Empty)
        {
            return Problem(statusCode: 400, title: "Supply one non-empty UUID as Idempotency-Key.");
        }

        var result = await checkoutService.CheckoutAsync(account.UserId, key, request, cancellationToken);
        return result.Status switch
        {
            CheckoutStatus.Succeeded => Ok(result.Checkout),
            CheckoutStatus.InvalidRequest => Problem(statusCode: 400, title: "Invalid checkout request."),
            CheckoutStatus.IneligibleBuyer => Forbid(),
            CheckoutStatus.CartUnavailable => Problem(statusCode: 409, title: "The active cart is empty or unavailable."),
            CheckoutStatus.Conflict => Problem(statusCode: 409, title: "The cart or checkout key is not eligible for this request."),
            CheckoutStatus.CurrencyUnavailable => Problem(statusCode: 503, title: "Checkout is unavailable."),
            _ => throw new InvalidOperationException("Unexpected checkout result.")
        };
    }
}
