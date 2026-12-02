using Ecommerce_Backend.Domain.Enums.Order;
using Ecommerce_Backend.Domain.Enums.Payment;

namespace Ecommerce_Backend.Application.DTOs.Order;

public sealed record SupplierOrderSummary(
    Guid OrderId,
    decimal Total,
    string Currency,
    OrderPaymentState OrderPaymentState,
    PaymentMethod PaymentMethod,
    PaymentStatus? PaymentStatus);

public sealed record SupplierOrderListResponse(
    IReadOnlyList<SupplierOrderSummary> Items,
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages);
