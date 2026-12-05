using Ecommerce_Backend.Application.DTOs.Review;
using ReviewEntity = Ecommerce_Backend.Domain.Entities.Review.Review;
using FluentValidation;

namespace Ecommerce_Backend.Application.Validators.Review;

public sealed class CreateReviewRequestValidator : AbstractValidator<CreateReviewRequest>
{
    public CreateReviewRequestValidator()
    {
        RuleFor(request => request.ProductId).GreaterThan(0);
        RuleFor(request => request.Rating).InclusiveBetween(ReviewEntity.MinimumRating, ReviewEntity.MaximumRating);
        RuleFor(request => request.Comment).MaximumLength(ReviewEntity.MaximumCommentLength);
    }
}
