using Ecommerce_Backend.Domain.Enums.Order;
using Ecommerce_Backend.Domain.Enums.Payment;

namespace Ecommerce_Backend.Application.DTOs.Order;

public sealed record OrderDetailsResponse(
    Guid OrderId,
    int SupplierId,
    string SupplierBusinessName,
    OrderPaymentState OrderPaymentState,
    decimal Total,
    string Currency,
    OrderPaymentDetailsResponse? Payment,
    IReadOnlyList<OrderItemResponse> Items)
{
    public PaymentInstructionsResponse? PaymentInstructions { get; init; }
}

public sealed record OrderPaymentDetailsResponse(
    PaymentMethod Method,
    PaymentStatus Status,
    decimal AmountDue,
    DateTimeOffset? ConfirmedAtUtc);

public sealed record OrderItemResponse(
    int ProductId,
    string ProductName,
    int Quantity,
    decimal UnitPrice,
    decimal LineTotal);

public sealed record PaymentInstructionsResponse(string Message, string? ReferenceSubmissionPath = null);
