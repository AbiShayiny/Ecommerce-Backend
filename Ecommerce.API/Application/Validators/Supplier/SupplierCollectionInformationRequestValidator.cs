using Ecommerce_Backend.Application.DTOs.Supplier;
using FluentValidation;

namespace Ecommerce_Backend.Application.Validators.Supplier;

public sealed class SupplierCollectionInformationRequestValidator
    : AbstractValidator<SupplierCollectionInformationRequest>
{
    public SupplierCollectionInformationRequestValidator()
    {
        RuleFor(request => request.CollectionAddress).NotEmpty().MaximumLength(500)
            .OverridePropertyName("collectionAddress");
        RuleFor(request => request.CollectionDistrict).NotEmpty().MaximumLength(100)
            .OverridePropertyName("collectionDistrict");
        RuleFor(request => request.CollectionInstructions).MaximumLength(1000)
            .OverridePropertyName("collectionInstructions");
        RuleFor(request => request.ConfirmsActualCollectionLocation).Equal(true)
            .WithMessage("Confirm that these details describe the actual collection location.")
            .OverridePropertyName("confirmsActualCollectionLocation");
    }
}
