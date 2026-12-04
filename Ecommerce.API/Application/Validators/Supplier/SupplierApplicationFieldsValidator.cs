using Ecommerce_Backend.Application.DTOs.Supplier;
using FluentValidation;

namespace Ecommerce_Backend.Application.Validators.Supplier;

public sealed class SupplierApplicationFieldsValidator<TRequest> : AbstractValidator<TRequest>
    where TRequest : SupplierApplicationFieldsRequest
{
    public SupplierApplicationFieldsValidator()
    {
        RuleFor(request => request.BusinessName).NotEmpty();
        RuleFor(request => request.BusinessRegistrationNumber).NotEmpty().MaximumLength(50);
        RuleFor(request => request.ContactNumber).NotEmpty();
        RuleFor(request => request.District).NotEmpty();
        RuleFor(request => request.BusinessType).NotEmpty();
        RuleFor(request => request.BusinessOfficialMail).NotEmpty().EmailAddress();
        RuleFor(request => request.BusinessAddress).NotEmpty();
        RuleFor(request => request.CityOrTown).NotEmpty();
        RuleFor(request => request.FullName).NotEmpty();
        RuleFor(request => request.ResidentialAddress).NotEmpty();
        RuleFor(request => request.NICNumber).NotEmpty();
        RuleFor(request => request.MobileNumber).NotEmpty();
        RuleFor(request => request.CategoryIds).NotNull();
        RuleForEach(request => request.CategoryIds)
            .GreaterThan(0)
            .When(request => request.CategoryIds is not null);
    }
}
