using Ecommerce_Backend.Application.Services.Interfaces.Buyer;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce_Backend.Controllers.Buyer;

[ApiController]
[Authorize(Roles = UserRoles.Buyer)]
[Route("api/buyer/saved-products")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SavedProductsController(ISavedProductService savedProducts) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        return account is null ? Challenge() : Ok(await savedProducts.ListAsync(account.UserId, cancellationToken));
    }

    [HttpPut("{productId:int}")]
    public async Task<IActionResult> Save(int productId, CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null) return Challenge();
        if (productId <= 0) return Problem(statusCode: 400, title: "Product ID must be positive.");
        var result = await savedProducts.SaveAsync(account.UserId, productId, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpDelete("{productId:int}")]
    public async Task<IActionResult> Remove(int productId, CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null) return Challenge();
        if (productId <= 0) return Problem(statusCode: 400, title: "Product ID must be positive.");
        return await savedProducts.RemoveAsync(account.UserId, productId, cancellationToken) ? NoContent() : NotFound();
    }
}
