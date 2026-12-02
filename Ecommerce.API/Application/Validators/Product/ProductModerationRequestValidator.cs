using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Domain.Enums.Product;
using FluentValidation;

namespace Ecommerce_Backend.Application.Validators.Product;

public sealed class ProductModerationRequestValidator : AbstractValidator<ProductModerationRequest>
{
    public ProductModerationRequestValidator()
    {
        RuleFor(request => request.ModerationStatus)
            .Must(status => IsSuspension(status) ||
                string.Equals(status, nameof(ProductModerationStatus.Active), StringComparison.OrdinalIgnoreCase))
            .WithMessage("Moderation status must be Active or Suspended.");

        RuleFor(request => request.Reason)
            .NotEmpty()
            .When(request => IsSuspension(request.ModerationStatus));
    }

    private static bool IsSuspension(string? status) =>
        string.Equals(status, nameof(ProductModerationStatus.Suspended), StringComparison.OrdinalIgnoreCase);
}
