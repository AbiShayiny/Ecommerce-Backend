using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Bidding;
using Ecommerce_Backend.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce_Backend.Controllers.Supplier;

[ApiController]
[Authorize(Roles = UserRoles.Supplier)]
[Route("api/supplier/bidding/opportunities")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SupplierBiddingOpportunitiesController(
    ISupplierBiddingOpportunityService opportunities) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<SupplierBiddingOpportunityPage>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<SupplierBiddingOpportunityPage>> Get(
        [FromQuery] SupplierBiddingOpportunityQuery query, CancellationToken cancellationToken)
    {
        var allowedQueryFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "page", "pageSize", "categoryId"
        };
        foreach (var field in Request.Query.Keys)
        {
            if (!allowedQueryFields.Contains(field))
            {
                ModelState.AddModelError(field, "This query parameter is not supported.");
            }
        }

        foreach (var field in allowedQueryFields)
        {
            if (Request.Query.TryGetValue(field, out var values) &&
                (values.Count != 1 || string.IsNullOrWhiteSpace(values[0])))
            {
                ModelState.AddModelError(field, "Supply one non-empty value.");
            }
        }

        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null || account.UserId == Guid.Empty)
        {
            return Challenge();
        }

        var result = await opportunities.ListAsync(account.UserId, query, cancellationToken);
        return result is null ? Forbid() : Ok(result);
    }
}