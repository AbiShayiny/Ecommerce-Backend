using Ecommerce_Backend.Application.DTOs.Review;
using FluentValidation;

namespace Ecommerce_Backend.Application.Validators.Review;

public sealed class ReviewWriteRequestValidator : AbstractValidator<ReviewWriteRequest>
{
    public ReviewWriteRequestValidator()
    {
        RuleFor(request => request.Rating).InclusiveBetween(1, 5);
        RuleFor(request => request.Comment).MaximumLength(1000);
    }
}
