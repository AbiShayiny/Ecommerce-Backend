using Ecommerce_Backend.Application.DTOs.Category;
using FluentValidation;

namespace Ecommerce_Backend.Application.Validators.Category;

public sealed class CreateCategoryRequestValidator : AbstractValidator<CreateCategoryRequest>
{
    public CreateCategoryRequestValidator()
    {
        RuleFor(request => request.Code).NotEmpty().MaximumLength(64)
            .Matches(@"\A[a-z0-9]+(?:-[a-z0-9]+)*\z");
        RuleFor(request => request.Name).NotEmpty().MaximumLength(200);
        RuleFor(request => request.ParentId).GreaterThan(0);
    }
}
