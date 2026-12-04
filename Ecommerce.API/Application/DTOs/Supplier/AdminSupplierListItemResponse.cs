using Ecommerce_Backend.Domain.Enums.Supplier;

namespace Ecommerce_Backend.Application.DTOs.Supplier;

public sealed class AdminSupplierListItemResponse
{
    public int Id { get; init; }
    public required string AccountEmail { get; init; }
    public required string BusinessName { get; init; }
    public required string BusinessRegistrationNumber { get; init; }
    public required string BusinessType { get; init; }
    public required string OwnerContactName { get; init; }
    public required string Phone { get; init; }
    public required string BusinessOfficialMail { get; init; }
    public required string District { get; init; }
    public SupplierApprovalStatus ApprovalStatus { get; init; }
    public bool IsActive { get; init; }
}
