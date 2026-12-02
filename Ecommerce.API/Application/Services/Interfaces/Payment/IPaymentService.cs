using Ecommerce_Backend.Application.DTOs.Payment;

namespace Ecommerce_Backend.Application.Services.Interfaces.Payment;

public interface IPaymentService
{
    Task<PaymentOperationResult> SubmitAsync(
        Guid orderId, Guid buyerUserId, SubmitPaymentReferenceRequest request, CancellationToken cancellationToken);

    Task<PaymentOperationResult> ConfirmAsync(
        Guid orderId, Guid supplierUserId, ConfirmPaymentRequest request, CancellationToken cancellationToken);
}

public enum PaymentOperationStatus { Succeeded, InvalidRequest, Forbidden, NotFound, Conflict }

public sealed record PaymentOperationResult(PaymentOperationStatus Status, PaymentResponse? Payment = null);
