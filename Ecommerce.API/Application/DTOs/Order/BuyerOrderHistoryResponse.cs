using Ecommerce_Backend.Domain.Enums.Order;
using Ecommerce_Backend.Domain.Enums.Payment;

namespace Ecommerce_Backend.Application.DTOs.Order;

public sealed record BuyerOrderSummary(
    Guid OrderId,
    string SupplierBusinessName,
    decimal Total,
    string Currency,
    OrderPaymentState OrderPaymentState,
    PaymentMethod PaymentMethod,
    PaymentStatus? PaymentStatus);

public sealed record BuyerOrderHistoryResponse(
    IReadOnlyList<BuyerOrderSummary> Items,
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages);
