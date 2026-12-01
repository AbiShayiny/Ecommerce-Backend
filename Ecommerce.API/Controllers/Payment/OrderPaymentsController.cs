using Ecommerce_Backend.Application.DTOs.Payment;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Payment;
using Ecommerce_Backend.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce_Backend.Controllers.Payment;

[ApiController]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class OrderPaymentsController(IPaymentService paymentService) : ControllerBase
{
    [Authorize(Roles = UserRoles.Buyer)]
    [HttpPut("/api/orders/{orderId:guid}/payment/submission")]
    public async Task<ActionResult<PaymentResponse>> Submit(
        Guid orderId, [FromBody] SubmitPaymentReferenceRequest request, CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null)
        {
            return Unauthorized();
        }

        return ToResponse(await paymentService.SubmitAsync(orderId, account.UserId, request, cancellationToken));
    }

    [Authorize(Roles = UserRoles.Supplier)]
    [HttpPost("/api/supplier/orders/{orderId:guid}/payment/confirm")]
    public async Task<ActionResult<PaymentResponse>> Confirm(
        Guid orderId, [FromBody] ConfirmPaymentRequest request, CancellationToken cancellationToken)
    {
        var account = HttpContext.Features.Get<AuthenticatedJwtAccount>();
        if (account is null)
        {
            return Unauthorized();
        }

        return ToResponse(await paymentService.ConfirmAsync(orderId, account.UserId, request, cancellationToken));
    }

    private ActionResult<PaymentResponse> ToResponse(PaymentOperationResult result) => result.Status switch
    {
        PaymentOperationStatus.Succeeded => Ok(result.Payment),
        PaymentOperationStatus.InvalidRequest => Problem(statusCode: 400, title: "Invalid payment request."),
        PaymentOperationStatus.Forbidden => Forbid(),
        PaymentOperationStatus.NotFound => NotFound(),
        PaymentOperationStatus.Conflict => Problem(statusCode: 409, title: "Payment is not eligible for this operation."),
        _ => throw new InvalidOperationException("Unexpected payment operation result.")
    };
}
