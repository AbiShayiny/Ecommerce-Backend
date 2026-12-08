using System.ComponentModel.DataAnnotations;

namespace Ecommerce_Backend.Application.DTOs.Bidding;

public sealed class SupplierBiddingOpportunityQuery : IValidatableObject
{
    [Range(1, int.MaxValue)]
    public int Page { get; init; } = 1;

    [Range(1, 100)]
    public int PageSize { get; init; } = 25;

    [Range(1, int.MaxValue)]
    public int? CategoryId { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (((long)Page - 1) * PageSize > int.MaxValue)
        {
            yield return new ValidationResult(
                "The requested page offset is too large.", [nameof(Page)]);
        }
    }
}