using Ecommerce_Backend.Application.DTOs.Payment;
using Ecommerce_Backend.Application.Repositories.Interfaces.Payment;
using Ecommerce_Backend.Application.Repositories.Interfaces.Settlement;
using Ecommerce_Backend.Application.Services.Interfaces.Payment;
using Ecommerce_Backend.Domain.Enums.Payment;
using Ecommerce_Backend.Domain.Enums.Order;
using Ecommerce_Backend.Domain.Enums.Supplier;
using FluentValidation;
using OrderEntity = Ecommerce_Backend.Domain.Entities.Order.Order;
using PaymentEntity = Ecommerce_Backend.Domain.Entities.Payment.Payment;
using SettlementEntity = Ecommerce_Backend.Domain.Entities.Settlement.Settlement;

namespace Ecommerce_Backend.Application.Services.Implementations.Payment;

public sealed class PaymentService(
    IPaymentRepository repository,
    IValidator<SubmitPaymentReferenceRequest> submissionValidator,
    IValidator<ConfirmPaymentRequest> confirmationValidator,
    ISettlementWriter settlementWriter) : IPaymentService
{
    public async Task<PaymentOperationResult> SubmitAsync(
        Guid orderId, Guid buyerUserId, SubmitPaymentReferenceRequest request, CancellationToken cancellationToken)
    {
        var validation = await submissionValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return new(PaymentOperationStatus.InvalidRequest);
        }

        return await repository.ExecuteForOrderAsync<PaymentOperationResult>(orderId, null, (order, _) =>
        {
            if (order is null || order.BuyerUserId != buyerUserId)
            {
                return new(PaymentOperationStatus.NotFound);
            }

            var payment = GetPayablePayment(order);
            if (payment is null || !payment.CanSubmitReference)
            {
                return new(PaymentOperationStatus.Conflict);
            }

            payment.SubmitTransactionReference(request.TransactionReference!);
            return Success(order, payment);
        }, cancellationToken);
    }

    public async Task<PaymentOperationResult> ConfirmAsync(
        Guid orderId, Guid supplierUserId, ConfirmPaymentRequest request, CancellationToken cancellationToken)
    {
        var validation = await confirmationValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return new PaymentOperationResult(PaymentOperationStatus.InvalidRequest);
        }

        return await repository.ExecuteForOrderAsync<PaymentOperationResult>(orderId, supplierUserId, (order, supplier) =>
        {
            if (supplier is null || supplier.ApplicationUserId != supplierUserId ||
                supplier.ApprovalStatus != SupplierApprovalStatus.Approved)
            {
                return new(PaymentOperationStatus.Forbidden);
            }

            if (order is null || order.SupplierId != supplier.Id)
            {
                return new(PaymentOperationStatus.NotFound);
            }

            var payment = GetPayablePayment(order);
            if (payment is null || !payment.CanConfirmReceipt)
            {
                return new(PaymentOperationStatus.Conflict);
            }

            if (request.ReceivedAmount != order.Total)
            {
                return new(PaymentOperationStatus.InvalidRequest);
            }

            var confirmedAtUtc = DateTimeOffset.UtcNow;
            payment.ConfirmReceipt(supplierUserId, confirmedAtUtc);
            order.MarkPaymentConfirmed();
            if (payment.Method == PaymentMethod.PayOnCollection)
            {
                settlementWriter.StagePending(SettlementEntity.ForPaidCodOrder(order, confirmedAtUtc));
            }
            return Success(order, payment);
        }, cancellationToken);
    }

    private static PaymentEntity? GetPayablePayment(OrderEntity order) =>
        order.PaymentState == OrderPaymentState.AwaitingPayment &&
        order.Payment is { } payment && payment.Method == order.PaymentMethod &&
        payment.AmountDue == order.Total ? payment : null;

    private static PaymentOperationResult Success(OrderEntity order, PaymentEntity payment) =>
        new(PaymentOperationStatus.Succeeded, new PaymentResponse(
            order.Id, payment.Method, payment.Status, payment.AmountDue, order.Currency, payment.ConfirmedAtUtc));
}
