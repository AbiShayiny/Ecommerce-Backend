using Ecommerce_Backend.Application.DTOs.Category;
using FluentValidation;

namespace Ecommerce_Backend.Application.Validators.Category;

public sealed class UpdateCategoryRequestValidator : AbstractValidator<UpdateCategoryRequest>
{
    public UpdateCategoryRequestValidator()
    {
        RuleFor(request => request.Name).NotEmpty().MaximumLength(200);
        RuleFor(request => request.ParentId).GreaterThan(0).When(request => request.ParentId.HasValue);
        RuleFor(request => request.RowVersion).Must(version => version is { Length: 8 })
            .WithMessage("A valid category row version is required.");
        RuleFor(request => request.Description).MaximumLength(2000);
    }
}
