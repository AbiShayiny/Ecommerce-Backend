using Ecommerce_Backend.Application.DTOs.Review;
using Ecommerce_Backend.Domain.Enums.Review;
using FluentValidation;

namespace Ecommerce_Backend.Application.Validators.Review;

public sealed class AdminModerateReviewRequestValidator : AbstractValidator<AdminModerateReviewRequest>
{
    public AdminModerateReviewRequestValidator()
    {
        RuleFor(request => request.ModerationStatus)
            .NotEmpty()
            .Must(value => Enum.TryParse<ReviewModerationStatus>(value, true, out var status) &&
                status is ReviewModerationStatus.Approved or ReviewModerationStatus.Hidden or ReviewModerationStatus.Rejected)
            .WithMessage("Moderation status must be Approved, Hidden, or Rejected.");
        RuleFor(request => request.Reason).MaximumLength(1000).When(request => request.Reason is not null);
        RuleFor(request => request.ETag).MaximumLength(200).When(request => request.ETag is not null);
    }
}
