using Ecommerce_Backend.Domain.Enums.Payment;
using Ecommerce_Backend.Domain.Enums.Settlement;

namespace Ecommerce_Backend.Application.DTOs.Settlement;

public sealed record SettlementPageResponse(
    IReadOnlyList<SettlementSummaryResponse> Items,
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages);

public sealed record SettlementSummaryResponse(
    Guid SettlementId,
    Guid OrderId,
    int SupplierId,
    string SupplierBusinessName,
    decimal OrderAmount,
    decimal CommissionAmount,
    decimal NetAmount,
    string Currency,
    SettlementStatus SettlementStatus,
    DateTime CreatedAtUtc,
    DateTime? ApprovedAtUtc,
    DateTime? RejectedAtUtc,
    DateTime? PaidAtUtc);

public sealed record SettlementDetailsResponse(
    Guid SettlementId,
    Guid OrderId,
    int SupplierId,
    string SupplierBusinessName,
    decimal OrderAmount,
    decimal CommissionAmount,
    decimal NetAmount,
    string Currency,
    SettlementStatus SettlementStatus,
    DateTime CreatedAtUtc,
    DateTime? ApprovedAtUtc,
    DateTime? RejectedAtUtc,
    DateTime? PaidAtUtc,
    PaymentMethod PaymentMethod,
    PaymentStatus PaymentStatus,
    DateTime? PaymentConfirmedAtUtc);
