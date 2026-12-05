using Ecommerce_Backend.Application.DTOs.Review;
using FluentValidation;
using ReviewEntity = Ecommerce_Backend.Domain.Entities.Review.Review;

namespace Ecommerce_Backend.Application.Validators.Review;

public sealed class UpdateReviewRequestValidator : AbstractValidator<UpdateReviewRequest>
{
    public UpdateReviewRequestValidator()
    {
        RuleFor(request => request.Rating).InclusiveBetween(ReviewEntity.MinimumRating, ReviewEntity.MaximumRating);
        RuleFor(request => request.Comment).MaximumLength(ReviewEntity.MaximumCommentLength);
    }
}
