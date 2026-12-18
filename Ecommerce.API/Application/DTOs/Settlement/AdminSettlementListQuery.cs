using System.ComponentModel.DataAnnotations;

namespace Ecommerce_Backend.Application.DTOs.Settlement;

public sealed class AdminSettlementListQuery : SettlementListQuery
{
    [Range(1, int.MaxValue)]
    public int? SupplierId { get; init; }
}
