using Ecommerce_Backend.Application.DTOs.Supplier;
using FluentValidation;

namespace Ecommerce_Backend.Application.Validators.Supplier;

public sealed class ReplaceSupplierCategoriesRequestValidator : AbstractValidator<ReplaceSupplierCategoriesRequest>
{
    public ReplaceSupplierCategoriesRequestValidator()
    {
        RuleFor(request => request.CategoryIds).NotNull();
        RuleForEach(request => request.CategoryIds)
            .GreaterThan(0)
            .When(request => request.CategoryIds is not null);
    }
}
