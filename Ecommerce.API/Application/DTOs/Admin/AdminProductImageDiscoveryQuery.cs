using System.ComponentModel.DataAnnotations;
using Ecommerce_Backend.Domain.Enums.Product;

namespace Ecommerce_Backend.Application.DTOs.Admin;

public sealed class AdminProductImageDiscoveryQuery : IValidatableObject
{
    [Range(1, int.MaxValue)] public int Page { get; init; } = 1;
    [Range(1, 100)] public int PageSize { get; init; } = 25;
    [EnumDataType(typeof(ProductImageModerationStatus))] public ProductImageModerationStatus? ModerationStatus { get; init; }
    [StringLength(100)] public string? Search { get; init; }
    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (((long)Page - 1) * PageSize > int.MaxValue)
            yield return new("The requested page offset exceeds the supported range.", [nameof(Page)]);
    }
}
