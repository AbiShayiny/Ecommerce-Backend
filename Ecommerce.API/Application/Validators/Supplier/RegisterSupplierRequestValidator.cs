using Ecommerce_Backend.Application.DTOs.Supplier;
using FluentValidation;
using Microsoft.AspNetCore.Http;

namespace Ecommerce_Backend.Application.Validators.Supplier;

public sealed class RegisterSupplierRequestValidator : AbstractValidator<RegisterSupplierRequest>
{
    private const long MaximumDocumentSizeBytes = 5L * 1024 * 1024;

    public RegisterSupplierRequestValidator()
    {
        Include(new SupplierApplicationFieldsValidator<RegisterSupplierRequest>());
        RuleFor(request => request.Email).NotEmpty().EmailAddress();
        RuleFor(request => request.Password).NotEmpty().MinimumLength(Ecommerce_Backend.Domain.Constants.PasswordPolicy.MinimumLength).MaximumLength(Ecommerce_Backend.Domain.Constants.PasswordPolicy.MaximumLength);
        RuleFor(request => request.ConfirmPassword).NotEmpty().Equal(request => request.Password);

        RuleFor(request => request.NicFrontDocument)
            .Cascade(CascadeMode.Stop)
            .NotNull()
            .Must(file => file.Length > 0).WithMessage("The front NIC document must not be empty.")
            .Must(file => file.Length <= MaximumDocumentSizeBytes).WithMessage("The front NIC document must not exceed 5 MB.")
            .Must(HasSupportedExtension).WithMessage("The front NIC document must have a .jpg, .jpeg or .png extension.");

        RuleFor(request => request.NicBackDocument)
            .Cascade(CascadeMode.Stop)
            .NotNull()
            .Must(file => file.Length > 0).WithMessage("The back NIC document must not be empty.")
            .Must(file => file.Length <= MaximumDocumentSizeBytes).WithMessage("The back NIC document must not exceed 5 MB.")
            .Must(HasSupportedExtension).WithMessage("The back NIC document must have a .jpg, .jpeg or .png extension.")
            .Must((request, file) => !ReferenceEquals(request.NicFrontDocument, file))
            .WithMessage("The front and back NIC documents must be separate files.");

    }

    internal static bool HasSupportedExtension(IFormFile file)
    {
        var extension = Path.GetExtension(file.FileName);
        return string.Equals(extension, ".jpg", StringComparison.OrdinalIgnoreCase)
            || string.Equals(extension, ".jpeg", StringComparison.OrdinalIgnoreCase)
            || string.Equals(extension, ".png", StringComparison.OrdinalIgnoreCase);
    }
}
