using Ecommerce_Backend.Application.DTOs.Product;
using FluentValidation;

namespace Ecommerce_Backend.Application.Validators.Product
{
    public sealed class UploadProductImageRequestValidator : AbstractValidator<UploadProductImageRequest>
    {
        private const long MaximumFileSizeBytes = 5L * 1024 * 1024;

        private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".jpg", ".jpeg", ".png", ".webp"
        };

        public UploadProductImageRequestValidator()
        {
            RuleFor(request => request.File)
                .Cascade(CascadeMode.Stop)
                .NotNull()
                .WithMessage("An image file is required.")
                .Must(file => file!.Length > 0)
                .WithMessage("The image file must not be empty.")
                .Must(file => file!.Length <= MaximumFileSizeBytes)
                .WithMessage("The image file must be at most 5 MB.")
                .Must(file => AllowedExtensions.Contains(Path.GetExtension(file!.FileName)))
                .WithMessage("The image filename must end in .jpg, .jpeg, .png, or .webp.");
        }
    }
}
