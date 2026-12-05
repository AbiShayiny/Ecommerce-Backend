using Ecommerce_Backend.Application.DTOs.Review;
using FluentValidation;

namespace Ecommerce_Backend.Application.Validators.Review;

public sealed class ProductReviewsQueryValidator : AbstractValidator<ProductReviewsQuery>
{
    public ProductReviewsQueryValidator()
    {
        RuleFor(query => query.Page).GreaterThanOrEqualTo(1);
        RuleFor(query => query.PageSize).InclusiveBetween(1, 100);
    }
}
