using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Domain.Entities.Product;
using FluentValidation;

namespace Ecommerce_Backend.Application.Validators.Admin;

public sealed class AdminProductImageModerationRequestValidator
    : AbstractValidator<AdminProductImageModerationRequest>
{
    public const int MaximumRejectionReasonLength = ProductImage.MaximumRejectionReasonLength;

    public AdminProductImageModerationRequestValidator()
    {
        RuleFor(request => request.ModerationStatus)
            .Must(status => string.Equals(status, "Approved", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(status, "Rejected", StringComparison.OrdinalIgnoreCase))
            .WithMessage("Moderation status must be Approved or Rejected.");

        When(request => string.Equals(
                request.ModerationStatus, "Rejected", StringComparison.OrdinalIgnoreCase),
            () => RuleFor(request => request.RejectionReason)
                .Must(reason => !string.IsNullOrWhiteSpace(reason))
                .WithMessage("A non-empty rejection reason is required.")
                .Must(reason => reason is null || reason.Trim().Length <= MaximumRejectionReasonLength)
                .WithMessage($"Rejection reason must not exceed {MaximumRejectionReasonLength} characters."));

        When(request => string.Equals(
                request.ModerationStatus, "Approved", StringComparison.OrdinalIgnoreCase),
            () => RuleFor(request => request.RejectionReason)
                .Must(string.IsNullOrWhiteSpace)
                .WithMessage("A rejection reason is valid only for a rejection decision."));
    }
}
