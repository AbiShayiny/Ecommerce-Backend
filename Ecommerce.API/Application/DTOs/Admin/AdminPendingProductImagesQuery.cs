using System.ComponentModel.DataAnnotations;

namespace Ecommerce_Backend.Application.DTOs.Admin;

public sealed class AdminPendingProductImagesQuery : IValidatableObject
{
    public const int DefaultPage = 1;
    public const int DefaultPageSize = 25;
    public const int MaximumPageSize = 100;

    [Range(1, int.MaxValue)]
    public int Page { get; init; } = DefaultPage;

    [Range(1, MaximumPageSize)]
    public int PageSize { get; init; } = DefaultPageSize;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Page > 0 && PageSize > 0 && ((long)Page - 1) * PageSize > int.MaxValue)
        {
            yield return new ValidationResult(
                "The requested page offset exceeds the supported range.",
                [nameof(Page)]);
        }
    }
}
