using System.Text.Json;
using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Application.Validators.Admin;
using FluentValidation.TestHelper;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class UpdateAdminProfileRequestValidatorTests
{
    private readonly UpdateAdminProfileRequestValidator _validator = new();

    [Fact]
    public void ValidPhoneNumberPasses()
    {
        var result = _validator.TestValidate(new UpdateAdminProfileRequest
        {
            PhoneNumber = " 0771234567 "
        });

        result.ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void ExplicitNullRemovesPhoneNumber()
    {
        var request = JsonSerializer.Deserialize<UpdateAdminProfileRequest>(
            "{\"phoneNumber\":null}", JsonSerializerOptions.Web)!;

        var result = _validator.TestValidate(request);

        Assert.True(request.PhoneNumberWasProvided);
        Assert.Null(request.PhoneNumber);
        result.ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void MissingPhoneNumberIsRejected()
    {
        var result = _validator.TestValidate(new UpdateAdminProfileRequest());

        result.ShouldHaveValidationErrorFor(request => request.PhoneNumber)
            .WithErrorMessage("PhoneNumber is required.");
    }

    [Theory]
    [InlineData("   ")]
    [InlineData("not a phone number")]
    public void InvalidPhoneNumbersAreRejected(string phoneNumber)
    {
        var result = _validator.TestValidate(new UpdateAdminProfileRequest
        {
            PhoneNumber = phoneNumber
        });

        result.ShouldHaveValidationErrorFor(request => request.PhoneNumber);
    }

    [Fact]
    public void UnknownPrivilegedPropertiesAreRejectedDuringJsonBinding()
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<UpdateAdminProfileRequest>(
            "{\"phoneNumber\":\"0771234567\",\"role\":\"Admin\"}",
            JsonSerializerOptions.Web));
    }

    [Fact]
    public void PhoneNumberLengthIsBounded()
    {
        var result = _validator.TestValidate(new UpdateAdminProfileRequest
        {
            PhoneNumber = new string('1', UpdateAdminProfileRequestValidator.MaximumPhoneLength + 1)
        });

        result.ShouldHaveValidationErrorFor(request => request.PhoneNumber);
    }
}
