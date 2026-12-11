using Ecommerce_Backend.Application.DTOs.Supplier;
using FluentValidation;

namespace Ecommerce_Backend.Application.Validators.Supplier;

public sealed class UpdateSupplierProfileRequestValidator : AbstractValidator<UpdateSupplierProfileRequest>
{
    public const int MaximumPhoneLength = 32;
    public const int MaximumDistrictLength = 100;
    public const int MaximumCompanyDescriptionLength = 2000;
    public const int MaximumBusinessOfficialMailLength = 254;
    public const int MaximumAddressLength = 500;
    public const int MaximumCityOrTownLength = 100;

    public UpdateSupplierProfileRequestValidator()
    {
        RuleFor(request => request.Phone).NotEmpty().MaximumLength(MaximumPhoneLength);
        RuleFor(request => request.District).NotEmpty().MaximumLength(MaximumDistrictLength);
        RuleFor(request => request.CompanyDescription)
            .MaximumLength(MaximumCompanyDescriptionLength);
        RuleFor(request => request.BusinessOfficialMail)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .EmailAddress()
            .MaximumLength(MaximumBusinessOfficialMailLength);
        RuleFor(request => request.BusinessAddress).NotEmpty().MaximumLength(MaximumAddressLength);
        RuleFor(request => request.CityOrTown).NotEmpty().MaximumLength(MaximumCityOrTownLength);
        RuleFor(request => request.OwnerResidentialAddress).NotEmpty().MaximumLength(MaximumAddressLength);
        RuleFor(request => request.AdditionalProperties)
            .Must(properties => properties is null || properties.Count == 0)
            .WithMessage("Unknown and protected properties are not allowed.");
    }
}
