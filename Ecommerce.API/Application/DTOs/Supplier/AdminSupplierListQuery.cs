using Ecommerce_Backend.Domain.Enums.Supplier;

namespace Ecommerce_Backend.Application.DTOs.Supplier;

public sealed class AdminSupplierListQuery
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
    public string? BusinessName { get; set; }
    public string? AccountEmail { get; set; }
    public SupplierApprovalStatus? ApprovalStatus { get; set; }
    public bool? IsActive { get; set; }
}
