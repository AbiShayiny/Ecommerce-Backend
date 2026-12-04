namespace Ecommerce_Backend.Application.DTOs.Admin;

public sealed record SupplierApprovalRequest(
    string? ApprovalStatus,
    string? RejectionReason = null);
