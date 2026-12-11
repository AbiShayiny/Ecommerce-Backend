using Ecommerce_Backend.Domain.Enums.Supplier;

namespace Ecommerce_Backend.Application.DTOs.Supplier;

public sealed record SupplierReapplicationResponse(
    SupplierApprovalStatus ApprovalStatus,
    DateTime ReappliedAtUtc);
