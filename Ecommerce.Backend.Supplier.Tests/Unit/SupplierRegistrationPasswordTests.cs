using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Validators.Supplier;
using FluentValidation.TestHelper;
using Xunit;
using System.ComponentModel.DataAnnotations;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class SupplierRegistrationPasswordTests
{
    [Theory]
    [InlineData(7, false)]
    [InlineData(8, true)]
    [InlineData(14, true)]
    [InlineData(15, true)]
    [InlineData(128, true)]
    [InlineData(129, false)]
    public void PasswordLengthMatchesRegistrationPolicy(int length, bool valid)
    {
        var password = new string('x', length);
        var request = new RegisterSupplierRequest { Password = password, ConfirmPassword = password, CategoryIds = [], NicFrontDocument = null!, NicBackDocument = null! };
        var result = new RegisterSupplierRequestValidator().TestValidate(request, options => options.IncludeProperties(x => x.Password));
        if (valid) result.ShouldNotHaveValidationErrorFor(x => x.Password);
        else result.ShouldHaveValidationErrorFor(x => x.Password);
        var legacyRequest = new SupplierRegistrationRequest { Password = password };
        var context = new ValidationContext(legacyRequest) { MemberName = nameof(SupplierRegistrationRequest.Password) };
        Assert.Equal(valid, Validator.TryValidateProperty(password, context, new List<ValidationResult>()));
    }

    [Fact]
    public void ConfirmationMustMatchIndependently()
    {
        var request = new RegisterSupplierRequest { Password = "abcdefgh", ConfirmPassword = "abcdefgi", CategoryIds = [], NicFrontDocument = null!, NicBackDocument = null! };
        var result = new RegisterSupplierRequestValidator().TestValidate(request, options => options.IncludeProperties(x => x.ConfirmPassword));
        result.ShouldHaveValidationErrorFor(x => x.ConfirmPassword);
    }
}
