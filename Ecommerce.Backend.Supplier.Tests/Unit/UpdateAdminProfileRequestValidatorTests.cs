using System.Text.Json;
using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Application.Validators.Admin;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class UpdateAdminProfileRequestValidatorTests
{
    private readonly UpdateAdminProfileRequestValidator _validator = new();

    [Fact]
    public async Task ExplicitNullIsValidAndPhoneNumberIsTrimmedBeforeValidation()
    {
        var clear = await _validator.ValidateAsync(new UpdateAdminProfileRequest { PhoneNumber = null });
        var trimmed = new UpdateAdminProfileRequest { PhoneNumber = " 0771234567 " };
        var valid = await _validator.ValidateAsync(trimmed);

        Assert.True(clear.IsValid);
        Assert.True(valid.IsValid);
        Assert.Equal("0771234567", trimmed.PhoneNumber);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-a-phone")]
    [InlineData("077123456789012345678901234567890123")]
    public async Task EmptyWhitespaceInvalidAndOverlongPhoneNumbersAreRejected(string phoneNumber)
    {
        var request = new UpdateAdminProfileRequest { PhoneNumber = phoneNumber };

        var result = await _validator.ValidateAsync(request);

        Assert.False(result.IsValid);
    }

    [Fact]
    public void PhoneNumberPropertyMustBePresentAndUnknownPropertiesAreRejected()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);

        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<UpdateAdminProfileRequest>("{}", options));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<UpdateAdminProfileRequest>(
            "{\"phoneNumber\":\"0771234567\",\"role\":\"Admin\"}", options));
        var explicitNull = JsonSerializer.Deserialize<UpdateAdminProfileRequest>(
            "{\"phoneNumber\":null}", options);
        Assert.NotNull(explicitNull);
        Assert.Null(explicitNull.PhoneNumber);
    }
}
