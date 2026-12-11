using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Application.Services.Implementations.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Enums.Supplier;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce_Backend.Controllers.Admin;

[ApiController]
[Authorize(Roles = UserRoles.Admin)]
[Route("api/admin/suppliers")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class AdminSuppliersController(
    AdminSupplierApprovalService approvalService,
    IValidator<SupplierApprovalRequest> validator) : ControllerBase
{
    [HttpPut("{supplierId:int}/approval-status")]
    [ProducesResponseType<SupplierApprovalResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<SupplierApprovalResponse>> SetApprovalStatus(
        int supplierId, [FromBody] SupplierApprovalRequest request, CancellationToken cancellationToken)
    {
        var actor = HttpContext.Features.Get<AuthenticatedJwtAccount>();

        if (actor is null)
        {
            return Challenge();
        }

        var validation = await validator.ValidateAsync(request, cancellationToken);
        foreach (var error in validation.Errors)
        {
            ModelState.AddModelError(error.PropertyName, error.ErrorMessage);
        }

        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        var decision = Enum.Parse<SupplierApprovalStatus>(request.ApprovalStatus!, ignoreCase: true);
        var result = await approvalService.DecideAsync(
            supplierId, actor.UserId, decision, request.RejectionReason, cancellationToken);
        if (result.Outcome == Ecommerce_Backend.Application.DTOs.Supplier.SupplierManagementOutcome.NotFound)
        {
            return NotFound();
        }

        if (result.Outcome != Ecommerce_Backend.Application.DTOs.Supplier.SupplierManagementOutcome.Succeeded)
        {
            return Problem(
                title: result.Outcome == Ecommerce_Backend.Application.DTOs.Supplier.SupplierManagementOutcome.DocumentsNotReady
                    ? "Both current NIC documents must pass verification and malware scanning before approval."
                    : "The supplier cannot transition to the requested approval status.",
                statusCode: StatusCodes.Status409Conflict);
        }

        return Ok(new SupplierApprovalResponse(supplierId, decision.ToString()));
    }
}
