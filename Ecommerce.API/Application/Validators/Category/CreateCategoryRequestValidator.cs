using Ecommerce_Backend.Application.DTOs.Category;
using FluentValidation;

namespace Ecommerce_Backend.Application.Validators.Category;

public sealed class CreateCategoryRequestValidator : AbstractValidator<CreateCategoryRequest>
{
    public CreateCategoryRequestValidator()
    {
        RuleFor(request => request.Name).NotEmpty().MaximumLength(200);
        RuleFor(request => request.Code)
            .MaximumLength(64)
            .Matches(@"\A[a-z0-9]+(?:-[a-z0-9]+)*\z")
            .When(request => !string.IsNullOrWhiteSpace(request.Code));
        RuleFor(request => request.ParentId).GreaterThan(0).When(request => request.ParentId.HasValue);
        RuleFor(request => request.Description).MaximumLength(2000);
    }
}
