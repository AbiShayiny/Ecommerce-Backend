using Ecommerce_Backend.Application.Services.Implementations.Buyer;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce_Backend.Controllers.Buyer;

[ApiController]
[Authorize(Roles = UserRoles.Buyer)]
[Route("api/buyer/saved-products")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class BuyerSavedProductsController(SavedProductService savedProducts) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<SavedProductResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<IReadOnlyList<SavedProductResponse>>> List(CancellationToken cancellationToken)
    {
        if (BuyerUserId() is not { } userId) return Challenge();
        return Ok(await savedProducts.ListAsync(userId, cancellationToken));
    }

    [HttpPut("{productId:int}")]
    [ProducesResponseType<SavedProductResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SavedProductResponse>> Save(int productId, CancellationToken cancellationToken)
    {
        if (BuyerUserId() is not { } userId) return Challenge();
        var (outcome, product) = await savedProducts.SaveAsync(userId, productId, cancellationToken);
        return outcome == SaveProductOutcome.Saved ? Ok(product) : NotFound();
    }

    [HttpDelete("{productId:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Remove(int productId, CancellationToken cancellationToken)
    {
        if (BuyerUserId() is not { } userId) return Challenge();
        await savedProducts.RemoveAsync(userId, productId, cancellationToken);
        return NoContent();
    }

    private Guid? BuyerUserId()
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        return account is null || account.UserId == Guid.Empty ? null : account.UserId;
    }
}
