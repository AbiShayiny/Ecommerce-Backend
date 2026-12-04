using Ecommerce_Backend.Application.DTOs.Category;
using FluentValidation;

namespace Ecommerce_Backend.Application.Validators.Category;

public sealed class UpdateCategoryRequestValidator : AbstractValidator<UpdateCategoryRequest>
{
    public UpdateCategoryRequestValidator()
    {
        RuleFor(request => request.Name).NotEmpty().MaximumLength(200);
    }
}
