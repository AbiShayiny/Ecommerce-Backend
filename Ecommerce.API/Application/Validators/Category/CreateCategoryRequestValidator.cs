using Ecommerce_Backend.Application.DTOs.Category;
using FluentValidation;

namespace Ecommerce_Backend.Application.Validators.Category;

public sealed class CreateCategoryRequestValidator : AbstractValidator<CreateCategoryRequest>
{
    public CreateCategoryRequestValidator()
    {
        RuleFor(request => request.Name).NotEmpty().MaximumLength(200);
        RuleFor(request => request.ParentCategoryId)
            .GreaterThan(0)
            .When(request => request.ParentCategoryId.HasValue);
    }
}
