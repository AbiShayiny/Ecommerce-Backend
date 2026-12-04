using Ecommerce_Backend.Domain.Enums.Supplier;

namespace Ecommerce_Backend.Application.DTOs.Supplier;

public sealed class AdminSupplierDetailsResponse
{
    public int Id { get; init; }
    public required string AccountEmail { get; init; }
    public bool IsActive { get; init; }
    public SupplierApprovalStatus ApprovalStatus { get; init; }
    public string? RejectionReason { get; init; }
    public required string BusinessName { get; init; }
    public required string BusinessRegistrationNumber { get; init; }
    public required string BusinessType { get; init; }
    public required string BusinessOfficialMail { get; init; }
    public required string BusinessAddress { get; init; }
    public required string District { get; init; }
    public required string CityOrTown { get; init; }
    public string? CompanyDescription { get; init; }
    public required string OwnerContactName { get; init; }
    public required string Phone { get; init; }
    public required string OwnerMobileNumber { get; init; }
    public IReadOnlyList<AdminSupplierCategoryResponse> SelectedCategories { get; init; } =
        Array.Empty<AdminSupplierCategoryResponse>();
    public IReadOnlyList<AdminSupplierReviewHistoryResponse> ReviewHistory { get; init; } =
        Array.Empty<AdminSupplierReviewHistoryResponse>();
}
