using Ecommerce_Backend.Application.DTOs.Review;
using Ecommerce_Backend.Application.Services.Interfaces.Review;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce_Backend.Controllers.Review;

[ApiController]
[AllowAnonymous]
[Route("api/products/{productId:int}/reviews")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PublicReviewsController(IReviewService reviews) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<PublicReviewsPageResponse>(StatusCodes.Status200OK)]
    public async Task<ActionResult<PublicReviewsPageResponse>> List(int productId, [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20, CancellationToken cancellationToken = default)
    {
        if (productId <= 0 || page < 1 || pageSize is < 1 or > 100)
            return Problem(statusCode: 400, title: "Invalid review request.");
        var result = await reviews.ListPublicAsync(productId, page, pageSize, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }
}
