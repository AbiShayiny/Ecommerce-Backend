using Ecommerce_Backend.Application.DTOs.Supplier;
using FluentValidation;

namespace Ecommerce_Backend.Application.Validators.Supplier;

public sealed class ReapplySupplierRequestValidator : AbstractValidator<ReapplySupplierRequest>
{
    public ReapplySupplierRequestValidator()
    {
        Include(new SupplierApplicationFieldsValidator<ReapplySupplierRequest>());
        RuleFor(request => request.AccountEmail).NotEmpty().EmailAddress();
        RuleFor(request => request.Password).NotEmpty();
        AddOptionalDocumentRules(request => request.NicFrontDocument, "front");
        AddOptionalDocumentRules(request => request.NicBackDocument, "back");
        RuleFor(request => request.NicBackDocument)
            .Must((request, back) => back is null || request.NicFrontDocument is null
                || !ReferenceEquals(request.NicFrontDocument, back))
            .WithMessage("The front and back NIC documents must be separate files.");
    }

    private void AddOptionalDocumentRules(
        System.Linq.Expressions.Expression<Func<ReapplySupplierRequest, Microsoft.AspNetCore.Http.IFormFile?>> selector,
        string side)
    {
        RuleFor(selector)
            .Must(file => file is null || (file.Length > 0 && file.Length <= 5L * 1024 * 1024))
            .WithMessage($"The {side} NIC document must be between 1 byte and 5 MB.")
            .Must(file => file is null || RegisterSupplierRequestValidator.HasSupportedExtension(file))
            .WithMessage($"The {side} NIC document must have a .jpg, .jpeg or .png extension.");
    }
}
