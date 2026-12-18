using Ecommerce_Backend.Application.DTOs.Review;
using FluentValidation;

namespace Ecommerce_Backend.Application.Validators.Review;

public sealed class AdminReviewListQueryValidator : AbstractValidator<AdminReviewListQuery>
{
    public AdminReviewListQueryValidator()
    {
        RuleFor(query => query.Page).InclusiveBetween(1, 2_147_483_647);
        RuleFor(query => query.PageSize).InclusiveBetween(1, 100);
        RuleFor(query => query.ProductId).GreaterThan(0).When(query => query.ProductId.HasValue);
        RuleFor(query => query.Search).MaximumLength(100).When(query => query.Search is not null);
    }
}
