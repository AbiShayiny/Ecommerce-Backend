using System.ComponentModel.DataAnnotations;
using Ecommerce_Backend.Domain.Enums.Settlement;

namespace Ecommerce_Backend.Application.DTOs.Settlement;

public class SettlementListQuery : IValidatableObject
{
    [Range(1, int.MaxValue)]
    public int Page { get; init; } = 1;

    [Range(1, 100)]
    public int PageSize { get; init; } = 25;

    public SettlementStatus? Status { get; init; }
    public Guid? OrderId { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (OrderId == Guid.Empty)
        {
            yield return new ValidationResult("Order ID must be non-empty.", [nameof(OrderId)]);
        }
    }
}
