using Ecommerce_Backend.Application.DTOs.Product;
using FluentValidation;

namespace Ecommerce_Backend.Application.Validators.Product
{
    public sealed class ReorderProductImagesRequestValidator : AbstractValidator<ReorderProductImagesRequest>
    {
        public ReorderProductImagesRequestValidator()
        {
            RuleFor(request => request.ImageIds)
                .Cascade(CascadeMode.Stop)
                .NotNull()
                .Must(ids => ids.Count is >= 1 and <= 5)
                .WithMessage("Submit between one and five image IDs.")
                .Must(ids => ids.Distinct().Count() == ids.Count)
                .WithMessage("Image IDs must be unique.");

            RuleForEach(request => request.ImageIds).GreaterThan(0);
        }
    }
}
