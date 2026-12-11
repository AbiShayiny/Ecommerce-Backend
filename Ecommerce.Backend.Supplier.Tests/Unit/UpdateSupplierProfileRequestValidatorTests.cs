using System.Text.Json;
using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Validators.Supplier;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class UpdateSupplierProfileRequestValidatorTests
{
    private readonly UpdateSupplierProfileRequestValidator _validator = new();

    [Fact]
    public void ValidRequestPassesWithOptionalDescriptionOmitted()
    {
        var request = ValidRequest();
        typeof(UpdateSupplierProfileRequest).GetProperty(nameof(UpdateSupplierProfileRequest.CompanyDescription))!
            .SetValue(request, null);

        var result = _validator.Validate(request);

        Assert.True(result.IsValid);
    }

    [Fact]
    public void EveryEditableFieldExceptDescriptionIsRequired()
    {
        var result = _validator.Validate(new UpdateSupplierProfileRequest());

        Assert.Contains(result.Errors, error => error.PropertyName == nameof(UpdateSupplierProfileRequest.Phone));
        Assert.Contains(result.Errors, error => error.PropertyName == nameof(UpdateSupplierProfileRequest.District));
        Assert.Contains(result.Errors, error => error.PropertyName == nameof(UpdateSupplierProfileRequest.BusinessOfficialMail));
        Assert.Contains(result.Errors, error => error.PropertyName == nameof(UpdateSupplierProfileRequest.BusinessAddress));
        Assert.Contains(result.Errors, error => error.PropertyName == nameof(UpdateSupplierProfileRequest.CityOrTown));
        Assert.Contains(result.Errors, error => error.PropertyName == nameof(UpdateSupplierProfileRequest.OwnerResidentialAddress));
        Assert.DoesNotContain(result.Errors, error => error.PropertyName == nameof(UpdateSupplierProfileRequest.CompanyDescription));
    }

    [Fact]
    public void InvalidEmailAndOverlongFieldsFailValidation()
    {
        var invalidEmail = ValidRequest();
        typeof(UpdateSupplierProfileRequest).GetProperty(nameof(UpdateSupplierProfileRequest.BusinessOfficialMail))!
            .SetValue(invalidEmail, "not-an-email");
        var emailResult = _validator.Validate(invalidEmail);
        Assert.Contains(emailResult.Errors, error => error.PropertyName == nameof(UpdateSupplierProfileRequest.BusinessOfficialMail));

        var overlong = ValidRequest();
        typeof(UpdateSupplierProfileRequest).GetProperty(nameof(UpdateSupplierProfileRequest.Phone))!
            .SetValue(overlong, new string('1', UpdateSupplierProfileRequestValidator.MaximumPhoneLength + 1));
        Assert.Contains(_validator.Validate(overlong).Errors,
            error => error.PropertyName == nameof(UpdateSupplierProfileRequest.Phone));
    }

    [Fact]
    public void UnknownAndProtectedPropertiesAreRejected()
    {
        var request = ValidRequest();
        typeof(UpdateSupplierProfileRequest).GetProperty(nameof(UpdateSupplierProfileRequest.AdditionalProperties))!
            .SetValue(request, new Dictionary<string, JsonElement>
            {
                ["approvalStatus"] = JsonDocument.Parse("2").RootElement.Clone(),
                ["supplierId"] = JsonDocument.Parse("123").RootElement.Clone()
            });

        var result = _validator.Validate(request);

        Assert.Contains(result.Errors, error => error.PropertyName == nameof(UpdateSupplierProfileRequest.AdditionalProperties));
    }

    private static UpdateSupplierProfileRequest ValidRequest() => new()
    {
        Phone = "0771112222",
        District = "Colombo",
        BusinessOfficialMail = "contact@example.test",
        BusinessAddress = "1 Main Street",
        CityOrTown = "Colombo",
        OwnerResidentialAddress = "2 Home Street"
    };
}
