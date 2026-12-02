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
[Route("api/cart/items")]
public sealed class CartController(ICartService carts) : ControllerBase
{
    [HttpGet("/api/cart")]
    [ProducesResponseType<CartViewResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<CartViewResponse>> View(CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty)
        {
            return Challenge();
        }

        try
        {
            return Ok(await carts.ViewAsync(account.UserId, cancellationToken));
        }
        catch (OverflowException)
        {
            return Problem(statusCode: 409, title: "The cart total exceeds the supported range.");
        }
    }

    [HttpPost]
    [ProducesResponseType<CartItemResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<CartItemResponse>> AddItem(
        [FromBody] AddCartItemRequest request, CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null)
        {
            return Challenge();
        }

        return ItemResult(await carts.AddItemAsync(account.UserId, request, cancellationToken));
    }

    [HttpPut("{productId}")]
    [ProducesResponseType<CartItemResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<CartItemResponse>> UpdateItem(
        [FromRoute] int productId, [FromBody] UpdateCartItemRequest request, CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null)
        {
            return Challenge();
        }

        return ItemResult(await carts.UpdateItemAsync(account.UserId, productId, request, cancellationToken));
    }

    [HttpDelete("{productId}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RemoveItem([FromRoute] int productId, CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null)
        {
            return Challenge();
        }

        return (await carts.RemoveItemAsync(account.UserId, productId, cancellationToken)) switch
        {
            RemoveCartItemStatus.Succeeded => NoContent(),
            RemoveCartItemStatus.InvalidProductId => Problem(statusCode: 400, title: "Product ID must be positive."),
            RemoveCartItemStatus.IneligibleBuyer => Challenge(),
            RemoveCartItemStatus.CartItemNotFound => NotFound(),
            _ => throw new InvalidOperationException("Unexpected cart item removal result.")
        };
    }

    private ActionResult<CartItemResponse> ItemResult(AddCartItemResult result) =>
        result.Status switch
        {
            AddCartItemStatus.Succeeded => Ok(result.Item),
            AddCartItemStatus.InvalidRequest => Problem(statusCode: 400, title: "Product ID and quantity must be positive."),
            AddCartItemStatus.IneligibleBuyer => Challenge(),
            AddCartItemStatus.ProductNotFound or AddCartItemStatus.CartItemNotFound => NotFound(),
            AddCartItemStatus.ProductUnavailable => Problem(statusCode: 409, title: "The product is unavailable for purchase."),
            AddCartItemStatus.InsufficientStock => Problem(statusCode: 409, title: "The resulting quantity exceeds available stock."),
            _ => throw new InvalidOperationException("Unexpected cart item result.")
        };
}
