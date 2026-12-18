using Ecommerce_Backend.Application.DTOs.Product;
using FluentValidation;

namespace Ecommerce_Backend.Application.Validators.Product;

public sealed class AdminProductImageListQueryValidator : AbstractValidator<AdminProductImageListQuery>
{
    public AdminProductImageListQueryValidator()
    {
        RuleFor(query => query.Page).InclusiveBetween(1, int.MaxValue);
        RuleFor(query => query.PageSize).InclusiveBetween(1, 100);
        RuleFor(query => query.ProductId).GreaterThan(0).When(query => query.ProductId.HasValue);
        RuleFor(query => query.Search).MaximumLength(100).When(query => query.Search is not null);
    }
}
