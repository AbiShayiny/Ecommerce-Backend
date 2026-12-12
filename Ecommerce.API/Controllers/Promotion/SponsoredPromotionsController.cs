using Ecommerce_Backend.Application.DTOs.Promotion;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Promotion;
using Ecommerce_Backend.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce_Backend.Controllers.Promotion;

[ApiController]
[Route("api/promotions")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SponsoredPromotionsController(ISponsoredPromotionService promotions) : ControllerBase
{
    [HttpGet("public")]
    [AllowAnonymous]
    public async Task<ActionResult<IReadOnlyList<PublicSponsoredProductResponse>>> Public(CancellationToken cancellationToken) => Ok(await promotions.ListPublicAsync(cancellationToken));

    [HttpGet("plans")]
    [AllowAnonymous]
    public ActionResult<IReadOnlyList<PromotionPlanResponse>> Plans() => Ok(promotions.Plans);

    [HttpGet("supplier")]
    [Authorize(Roles = UserRoles.Supplier)]
    public async Task<IActionResult> Supplier(CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        return account is null ? Challenge() : Ok(await promotions.ListSupplierAsync(account.UserId, cancellationToken));
    }

    [HttpPost("supplier/products/{productId:int}")]
    [Authorize(Roles = UserRoles.Supplier)]
    public async Task<IActionResult> Create(int productId, CreateSponsoredPromotionRequest request, CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null) return Challenge();
        if (productId <= 0 || string.IsNullOrWhiteSpace(request.ProductPlanId)) return Problem(statusCode: 400, title: "A valid product and promotion plan are required.");
        var result = await promotions.CreateAsync(account.UserId, productId, request.ProductPlanId.Trim(), cancellationToken);
        return result is null ? Conflict(new ProblemDetails { Status = 409, Title = "The product or promotion plan is not eligible." }) : Ok(result);
    }

    [HttpPost("supplier/{promotionId:guid}/payment")]
    [Authorize(Roles = UserRoles.Supplier)]
    public async Task<IActionResult> Payment(Guid promotionId, SubmitSponsoredPaymentRequest request, CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null) return Challenge();
        var result = await promotions.SubmitPaymentAsync(account.UserId, promotionId, request, cancellationToken);
        return result is null ? Conflict(new ProblemDetails { Status = 409, Title = "Payment can no longer be submitted for this promotion." }) : Ok(result);
    }

    [HttpGet("admin")]
    [Authorize(Roles = UserRoles.Admin)]
    public async Task<IActionResult> Admin(CancellationToken cancellationToken) => Ok(await promotions.ListAdminAsync(cancellationToken));

    [HttpPost("admin/{promotionId:guid}/verify-payment")]
    [Authorize(Roles = UserRoles.Admin)]
    public async Task<IActionResult> VerifyPayment(Guid promotionId, CancellationToken cancellationToken)
    {
        var result = await promotions.VerifyPaymentAsync(promotionId, cancellationToken);
        return result is null ? Conflict(new ProblemDetails { Status = 409, Title = "Payment is not awaiting verification." }) : Ok(result);
    }

    [HttpPost("admin/{promotionId:guid}/approve")]
    [Authorize(Roles = UserRoles.Admin)]
    public async Task<IActionResult> Approve(Guid promotionId, CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null) return Challenge();
        var result = await promotions.ApproveAsync(account.UserId, promotionId, cancellationToken);
        return result is null ? Conflict(new ProblemDetails { Status = 409, Title = "Promotion approval requirements are not met." }) : Ok(result);
    }

    [HttpPost("admin/{promotionId:guid}/reject")]
    [Authorize(Roles = UserRoles.Admin)]
    public async Task<IActionResult> Reject(Guid promotionId, RejectSponsoredPromotionRequest request, CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null) return Challenge();
        var result = await promotions.RejectAsync(account.UserId, promotionId, request.Reason, cancellationToken);
        return result is null ? Conflict(new ProblemDetails { Status = 409, Title = "Promotion cannot be rejected in its current state." }) : Ok(result);
    }
}
