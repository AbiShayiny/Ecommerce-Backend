using Ecommerce_Backend.Domain.Enums.Order;
using Ecommerce_Backend.Domain.Enums.Payment;

namespace Ecommerce_Backend.Application.DTOs.Admin;

public sealed record AdminOrderListResponse(
    IReadOnlyList<AdminOrderSummary> Items,
    int Page,
    int PageSize,
    int TotalCount);

public sealed record AdminOrderSummary(
    Guid OrderId,
    Guid BuyerUserId,
    int SupplierId,
    decimal Total,
    string Currency,
    OrderPaymentState OrderPaymentState,
    PaymentMethod PaymentMethod,
    PaymentStatus? PaymentStatus);
