using Ecommerce_Backend.Application.DTOs.Product;
using Ecommerce_Backend.Domain.Enums.Product;
using FluentValidation;

namespace Ecommerce_Backend.Application.Validators.Product;

public sealed class AdminProductImageModerationRequestValidator
    : AbstractValidator<AdminProductImageModerationRequest>
{
    public AdminProductImageModerationRequestValidator()
    {
        RuleFor(request => request.ModerationStatus)
            .NotEmpty()
            .Must(value => Enum.TryParse<ProductImageModerationStatus>(value, true, out var status) &&
                status is ProductImageModerationStatus.Approved or ProductImageModerationStatus.Rejected)
            .WithMessage("Moderation status must be Approved or Rejected.");

        RuleFor(request => request.RejectionReason)
            .NotEmpty()
            .MaximumLength(1000)
            .When(request => string.Equals(request.ModerationStatus, nameof(ProductImageModerationStatus.Rejected),
                StringComparison.OrdinalIgnoreCase));

        RuleFor(request => request.RejectionReason)
            .Must(string.IsNullOrWhiteSpace)
            .WithMessage("A rejection reason is only valid when rejecting an image.")
            .When(request => string.Equals(request.ModerationStatus, nameof(ProductImageModerationStatus.Approved),
                StringComparison.OrdinalIgnoreCase));
    }
}
